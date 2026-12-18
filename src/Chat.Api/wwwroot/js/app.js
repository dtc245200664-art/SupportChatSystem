/* ==========================================================================
   SupportChatSystem — Realtime Console Client (SignalR + REST + Telemetry)
   ========================================================================== */
(function () {
  "use strict";

  const state = {
    selectedConvId: null,
    selectedConversation: null,
    statusFilter: "",
    conversations: [],
    customerHub: null,
    agentHub: null,
    telemetryTimer: null
  };

  // DOM References
  const el = {
    globalHubDot: document.getElementById("globalHubDot"),
    globalHubText: document.getElementById("globalHubText"),
    themeToggleBtn: document.getElementById("themeToggleBtn"),
    accentButtons: document.querySelectorAll("[data-accent-choice]"),
    filterButtons: document.querySelectorAll(".filter-pill"),
    convCountChip: document.getElementById("convCountChip"),
    refreshConvBtn: document.getElementById("refreshConvBtn"),
    createConvForm: document.getElementById("createConvForm"),
    createConvBtn: document.getElementById("createConvBtn"),
    custId: document.getElementById("custId"),
    custName: document.getElementById("custName"),
    subject: document.getElementById("subject"),
    convList: document.getElementById("convList"),

    custHubState: document.getElementById("custHubState"),
    custGroupTag: document.getElementById("custGroupTag"),
    custSessionStrip: document.getElementById("custSessionStrip"),
    custStatusPill: document.getElementById("custStatusPill"),
    custClosedBanner: document.getElementById("custClosedBanner"),
    custMessages: document.getElementById("custMessages"),
    custComposer: document.getElementById("custComposer"),
    custInput: document.getElementById("custInput"),
    custSendBtn: document.getElementById("custSendBtn"),

    agentHubState: document.getElementById("agentHubState"),
    agentGroupTag: document.getElementById("agentGroupTag"),
    agentId: document.getElementById("agentId"),
    agentName: document.getElementById("agentName"),
    agentJoinBtn: document.getElementById("agentJoinBtn"),
    closeConvBtn: document.getElementById("closeConvBtn"),
    agentClosedBanner: document.getElementById("agentClosedBanner"),
    agentMessages: document.getElementById("agentMessages"),
    agentComposer: document.getElementById("agentComposer"),
    agentInput: document.getElementById("agentInput"),
    agentSendBtn: document.getElementById("agentSendBtn"),

    telemetryIdLabel: document.getElementById("telemetryIdLabel"),
    telemetryIdLabel2: document.getElementById("telemetryIdLabel2"),
    telemetrySyncLabel: document.getElementById("telemetrySyncLabel"),
    refreshTelemetryBtn: document.getElementById("refreshTelemetryBtn"),
    kpiTotalMessages: document.getElementById("kpiTotalMessages"),
    kpiCustomerMessages: document.getElementById("kpiCustomerMessages"),
    kpiAgentMessages: document.getElementById("kpiAgentMessages"),
    kpiFirstResponse: document.getElementById("kpiFirstResponse"),
    kpiDuration: document.getElementById("kpiDuration"),
    eventCountLabel: document.getElementById("eventCountLabel"),
    auditStream: document.getElementById("auditStream"),

    toastStack: document.getElementById("toastStack")
  };

  /* ------------------------------------------------------------------------
     Theme & Accent Persistence
     ------------------------------------------------------------------------ */
  function initThemeControls() {
    const currentAccent = document.documentElement.getAttribute("data-accent") || "indigo";
    markActiveAccent(currentAccent);

    el.themeToggleBtn.addEventListener("click", () => {
      const current = document.documentElement.getAttribute("data-theme") || "light";
      const next = current === "dark" ? "light" : "dark";
      document.documentElement.setAttribute("data-theme", next);
      try { localStorage.setItem("scs-theme", next); } catch (_) {}
    });

    el.accentButtons.forEach((btn) => {
      btn.addEventListener("click", () => {
        const accent = btn.getAttribute("data-accent-choice");
        document.documentElement.setAttribute("data-accent", accent);
        markActiveAccent(accent);
        try { localStorage.setItem("scs-accent", accent); } catch (_) {}
      });
    });
  }

  function markActiveAccent(accent) {
    el.accentButtons.forEach((btn) => {
      btn.classList.toggle("active", btn.getAttribute("data-accent-choice") === accent);
    });
  }

  /* ------------------------------------------------------------------------
     Toast Notifications
     ------------------------------------------------------------------------ */
  function showToast(title, message, variant = "info") {
    const node = document.createElement("div");
    node.className = `toast ${variant}`;
    node.innerHTML = `
      <span class="toast-dot"></span>
      <div class="toast-body">
        <div class="toast-title">${escapeHtml(title)}</div>
        <div class="toast-msg">${escapeHtml(message)}</div>
      </div>
    `;
    el.toastStack.appendChild(node);
    setTimeout(() => {
      node.style.opacity = "0";
      node.style.transform = "translateY(8px)";
      node.style.transition = "opacity 0.2s ease, transform 0.2s ease";
      setTimeout(() => node.remove(), 220);
    }, 4200);
  }

  /* ------------------------------------------------------------------------
     SignalR Hubs
     ------------------------------------------------------------------------ */
  function updateHubBadges() {
    const cState = hubStateText(state.customerHub);
    const aState = hubStateText(state.agentHub);

    setBadge(el.custHubState, cState);
    setBadge(el.agentHubState, aState);

    if (cState === "connected" && aState === "connected") {
      el.globalHubDot.className = "pulse-dot";
      el.globalHubText.textContent = "Hub Connected (/hubs/chat)";
    } else if (cState === "reconnecting" || aState === "reconnecting") {
      el.globalHubDot.className = "pulse-dot connecting";
      el.globalHubText.textContent = "Reconnecting /hubs/chat";
    } else {
      el.globalHubDot.className = "pulse-dot disconnected";
      el.globalHubText.textContent = "Hub Disconnected";
    }
  }

  function hubStateText(hub) {
    if (!hub) return "disconnected";
    switch (hub.state) {
      case signalR.HubConnectionState.Connected:
        return "connected";
      case signalR.HubConnectionState.Reconnecting:
      case signalR.HubConnectionState.Connecting:
        return "reconnecting";
      default:
        return "disconnected";
    }
  }

  function setBadge(target, stateStr) {
    target.textContent = stateStr;
    target.className = `conn-badge ${stateStr} mono`;
  }

  async function initHubs() {
    state.customerHub = new signalR.HubConnectionBuilder()
      .withUrl("/hubs/chat")
      .withAutomaticReconnect()
      .build();

    state.agentHub = new signalR.HubConnectionBuilder()
      .withUrl("/hubs/chat")
      .withAutomaticReconnect()
      .build();

    [state.customerHub, state.agentHub].forEach((hub) => {
      hub.onreconnecting(updateHubBadges);
      hub.onreconnected(async () => {
        updateHubBadges();
        if (state.selectedConvId) {
          await joinHubGroups(state.selectedConvId);
        }
      });
      hub.onclose(updateHubBadges);
    });

    state.customerHub.on("ReceiveMessage", (m) => {
      if (m.conversationId === state.selectedConvId) {
        appendMessage(el.custMessages, m);
        scheduleTelemetryRefresh();
      }
      loadConversations();
    });

    state.agentHub.on("ReceiveMessage", (m) => {
      if (m.conversationId === state.selectedConvId) {
        appendMessage(el.agentMessages, m);
      }
    });

    state.customerHub.on("AgentJoined", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        appendSystem(el.custMessages, `Agent ${conv.agentName || conv.agentId} joined (${conv.status})`);
        syncSelectedUi();
        scheduleTelemetryRefresh();
      }
      loadConversations();
    });

    state.agentHub.on("AgentJoined", (conv) => {
      if (conv.id === state.selectedConvId) {
        appendSystem(el.agentMessages, `Joined as ${conv.agentName || conv.agentId} (${conv.status})`);
        showToast("Agent Joined", `${conv.agentName || conv.agentId} is now Active on this session.`, "success");
      }
    });

    state.customerHub.on("ConversationClosed", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        appendSystem(el.custMessages, "Conversation closed");
        syncSelectedUi();
        scheduleTelemetryRefresh();
      }
      loadConversations();
    });

    state.agentHub.on("ConversationClosed", (conv) => {
      if (conv.id === state.selectedConvId) {
        appendSystem(el.agentMessages, "Conversation closed");
        showToast("Session Closed", `Conversation ${shortId(conv.id)} is now Closed.`, "info");
      }
    });

    state.customerHub.on("ConversationUpdated", (conv) => {
      if (conv && conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        syncSelectedUi();
      }
      loadConversations();
    });

    state.customerHub.on("Error", (err) => {
      showToast(`Customer Hub Error (${err.code || "ERR"})`, err.message || "Operation failed.", "error");
    });

    state.agentHub.on("Error", (err) => {
      showToast(`Agent Hub Error (${err.code || "ERR"})`, err.message || "Operation failed.", "error");
    });

    try {
      await Promise.all([state.customerHub.start(), state.agentHub.start()]);
      updateHubBadges();
    } catch (err) {
      updateHubBadges();
      showToast("SignalR Connection Failed", err.message || "Could not connect to /hubs/chat.", "error");
    }
  }

  async function joinHubGroups(convId) {
    const custId = el.custId.value.trim() || "CUS01";
    const custName = el.custName.value.trim() || "Customer";
    const agentId = el.agentId.value.trim() || "AGT01";
    const agentName = el.agentName.value.trim() || "Agent";

    await Promise.all([
      state.customerHub.invoke("JoinConversationGroup", convId, custId, custName, "Customer"),
      state.agentHub.invoke("JoinConversationGroup", convId, agentId, agentName, "Agent")
    ]);
  }

  /* ------------------------------------------------------------------------
     REST Calls: Conversations, Messages, Summary, Events
     ------------------------------------------------------------------------ */
  async function loadConversations() {
    const url = state.statusFilter
      ? `/conversations?status=${encodeURIComponent(state.statusFilter)}`
      : "/conversations";

    try {
      const res = await fetch(url);
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      const list = await res.json();
      state.conversations = Array.isArray(list) ? list : [];

      if (state.selectedConvId) {
        const match = state.conversations.find((c) => c.id === state.selectedConvId);
        if (match) {
          state.selectedConversation = match;
          syncSelectedUi();
        }
      }

      renderConversationList();
    } catch (err) {
      showToast("Failed to Load Conversations", err.message, "error");
    }
  }

  function renderConversationList() {
    el.convCountChip.textContent = String(state.conversations.length);
    el.convList.innerHTML = "";

    if (state.conversations.length === 0) {
      el.convList.innerHTML = `<div class="conv-empty">No conversations${state.statusFilter ? ` with status ${escapeHtml(state.statusFilter)}` : ""}.</div>`;
      return;
    }

    for (const c of state.conversations) {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "conv-item" + (c.id === state.selectedConvId ? " selected" : "");
      item.addEventListener("click", () => selectConversation(c.id));

      const agentMeta = c.agentName ? `<span>agent: ${escapeHtml(c.agentName)}</span>` : `<span>unassigned</span>`;
      const subjectText = c.subject ? escapeHtml(c.subject) : "No subject";

      item.innerHTML = `
        <div class="conv-top">
          <span class="conv-name">${escapeHtml(c.customerName)}</span>
          <span class="status-pill ${escapeHtml(c.status)}">${escapeHtml(c.status)}</span>
        </div>
        <div class="conv-subject">${subjectText}</div>
        <div class="conv-meta">
          <span>${shortId(c.id)}</span>
          <span>msgs: ${c.messageCount}</span>
          ${agentMeta}
        </div>
      `;
      el.convList.appendChild(item);
    }
  }

  async function createConversation(event) {
    event.preventDefault();
    const customerId = el.custId.value.trim();
    const customerName = el.custName.value.trim();
    const subject = el.subject.value.trim();

    if (!customerId || !customerName) {
      showToast("Missing Fields", "Customer ID and Customer Name are required.", "error");
      return;
    }

    el.createConvBtn.disabled = true;
    try {
      const res = await fetch("/conversations", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ customerId, customerName, subject })
      });
      const payload = await res.json();
      if (!res.ok) {
        showToast(`Create Failed (${payload.code || res.status})`, payload.message || "Request rejected.", "error");
        return;
      }
      showToast("Conversation Created", `Session ${shortId(payload.id)} queued as Waiting.`, "success");
      await loadConversations();
      await selectConversation(payload.id);
    } catch (err) {
      showToast("Network Error", err.message, "error");
    } finally {
      el.createConvBtn.disabled = false;
    }
  }

  async function selectConversation(id) {
    const previousId = state.selectedConvId;
    state.selectedConvId = id;

    try {
      if (previousId && previousId !== id) {
        await Promise.allSettled([
          state.customerHub.invoke("LeaveConversationGroup", previousId),
          state.agentHub.invoke("LeaveConversationGroup", previousId)
        ]);
      }

      const detailRes = await fetch(`/conversations/${id}`);
      if (detailRes.ok) {
        state.selectedConversation = await detailRes.json();
      } else {
        state.selectedConversation = state.conversations.find((c) => c.id === id) || null;
      }

      clearMessages(el.custMessages);
      clearMessages(el.agentMessages);

      await joinHubGroups(id);

      const msgRes = await fetch(`/conversations/${id}/messages`);
      if (msgRes.ok) {
        const history = await msgRes.json();
        if (history.length === 0) {
          appendSystem(el.custMessages, `Connected to ${groupName(id)}`);
          appendSystem(el.agentMessages, `Connected to ${groupName(id)}`);
        } else {
          for (const m of history) {
            appendMessage(el.custMessages, m);
            appendMessage(el.agentMessages, m);
          }
        }
      }

      syncSelectedUi();
      renderConversationList();
      await loadTelemetry();
    } catch (err) {
      showToast("Failed to Open Session", err.message, "error");
    }
  }

  async function agentJoin() {
    if (!state.selectedConvId) return;
    const agentId = el.agentId.value.trim();
    const agentName = el.agentName.value.trim();
    if (!agentId || !agentName) {
      showToast("Missing Agent Identity", "Enter both Agent ID and Agent Name.", "error");
      return;
    }

    try {
      await state.agentHub.invoke("AgentJoinConversation", state.selectedConvId, agentId, agentName);
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Join Failed", err.message, "error");
    }
  }

  async function sendAs(role, event) {
    event.preventDefault();
    if (!state.selectedConvId) return;

    const isCustomer = role === "Customer";
    const input = isCustomer ? el.custInput : el.agentInput;
    const content = input.value.trim();
    if (!content) return;

    const hub = isCustomer ? state.customerHub : state.agentHub;
    const senderId = (isCustomer ? el.custId.value : el.agentId.value).trim();
    const senderName = (isCustomer ? el.custName.value : el.agentName.value).trim();

    try {
      await hub.invoke("SendMessage", state.selectedConvId, senderId, senderName, role, content);
      input.value = "";
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Send Failed", err.message, "error");
    }
  }

  async function closeConversation() {
    if (!state.selectedConvId) return;
    const closedBy = el.agentId.value.trim() || "AGT01";
    try {
      await state.agentHub.invoke("CloseConversation", state.selectedConvId, closedBy);
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Close Failed", err.message, "error");
    }
  }

  /* ------------------------------------------------------------------------
     Telemetry: /summary + /events
     ------------------------------------------------------------------------ */
  function scheduleTelemetryRefresh() {
    if (state.telemetryTimer) clearTimeout(state.telemetryTimer);
    // Allow HistoryWorker a brief window to consume RabbitMQ & persist to PostgreSQL
    state.telemetryTimer = setTimeout(() => {
      loadTelemetry();
    }, 550);
  }

  async function loadTelemetry() {
    if (!state.selectedConvId) return;
    const id = state.selectedConvId;
    el.telemetrySyncLabel.textContent = "syncing...";

    try {
      const [summaryRes, eventsRes] = await Promise.all([
        fetch(`/conversations/${id}/summary`),
        fetch(`/conversations/${id}/events`)
      ]);

      if (summaryRes.ok) {
        const s = await summaryRes.json();
        el.kpiTotalMessages.textContent = String(s.totalMessages ?? 0);
        el.kpiCustomerMessages.textContent = String(s.customerMessages ?? 0);
        el.kpiAgentMessages.textContent = String(s.agentMessages ?? 0);
        el.kpiFirstResponse.textContent = formatSeconds(s.firstResponseSeconds);
        el.kpiDuration.textContent = formatSeconds(s.durationSeconds);
      }

      if (eventsRes.ok) {
        const events = await eventsRes.json();
        renderAuditEvents(Array.isArray(events) ? events : []);
      }

      el.telemetrySyncLabel.textContent = `synced ${new Date().toLocaleTimeString()}`;
    } catch (err) {
      el.telemetrySyncLabel.textContent = "sync error";
      showToast("Telemetry Sync Error", err.message, "error");
    }
  }

  function renderAuditEvents(events) {
    el.eventCountLabel.textContent = `${events.length} event${events.length === 1 ? "" : "s"}`;
    el.auditStream.innerHTML = "";

    if (events.length === 0) {
      el.auditStream.innerHTML = `<div class="audit-empty mono">No events persisted yet for this conversation.</div>`;
      return;
    }

    for (const ev of events) {
      const row = document.createElement("div");
      row.className = "audit-row";

      const occurred = new Date(ev.occurredAt);
      const processed = new Date(ev.processedAt);
      const lagMs = Math.max(0, Math.round(processed - occurred));
      const evClass = eventTypeClass(ev.eventType);

      row.innerHTML = `
        <span class="audit-event-type ${evClass}" title="${escapeHtml(ev.eventType)}">${escapeHtml(ev.eventType)}</span>
        <span class="audit-time">${occurred.toLocaleTimeString()} (+${lagMs}ms)</span>
        <span class="audit-payload" title="${escapeHtml(ev.payload)}">${escapeHtml(ev.payload)}</span>
      `;
      el.auditStream.appendChild(row);
    }
  }

  function eventTypeClass(type) {
    const t = String(type || "").toLowerCase();
    if (t.includes("created")) return "ev-created";
    if (t.includes("joined")) return "ev-joined";
    if (t.includes("closed")) return "ev-closed";
    return "ev-message";
  }

  /* ------------------------------------------------------------------------
     UI State Helpers
     ------------------------------------------------------------------------ */
  function syncSelectedUi() {
    const conv = state.selectedConversation;
    const hasSelection = Boolean(state.selectedConvId && conv);
    const isClosed = hasSelection && conv.status === "Closed";

    const grp = hasSelection ? groupName(conv.id) : "group: none";
    el.custGroupTag.textContent = grp;
    el.agentGroupTag.textContent = grp;

    el.telemetryIdLabel.textContent = hasSelection ? shortId(conv.id) : "{id}";
    el.telemetryIdLabel2.textContent = hasSelection ? shortId(conv.id) : "{id}";
    el.refreshTelemetryBtn.disabled = !hasSelection;

    if (hasSelection) {
      const subjectLabel = conv.subject ? ` — ${conv.subject}` : "";
      el.custSessionStrip.querySelector(".session-strip-text").textContent =
        `${conv.customerName} (${conv.customerId})${subjectLabel}`;
      el.custStatusPill.textContent = conv.status;
      el.custStatusPill.className = `status-pill ${conv.status}`;
    } else {
      el.custSessionStrip.querySelector(".session-strip-text").textContent =
        "Select or create a conversation to connect.";
      el.custStatusPill.className = "status-pill hidden";
    }

    el.custClosedBanner.classList.toggle("hidden", !isClosed);
    el.agentClosedBanner.classList.toggle("hidden", !isClosed);

    el.custInput.disabled = !hasSelection || isClosed;
    el.custSendBtn.disabled = !hasSelection || isClosed;
    el.agentInput.disabled = !hasSelection || isClosed;
    el.agentSendBtn.disabled = !hasSelection || isClosed;
    el.agentJoinBtn.disabled = !hasSelection || isClosed;
    el.closeConvBtn.disabled = !hasSelection || isClosed;
  }

  function clearMessages(container) {
    container.innerHTML = "";
  }

  function appendMessage(container, msg) {
    const empty = container.querySelector(".empty-messages");
    if (empty) empty.remove();

    const div = document.createElement("div");
    div.className = `msg ${escapeHtml(msg.senderRole)}`;
    const time = msg.sentAt ? new Date(msg.sentAt).toLocaleTimeString() : "";

    div.innerHTML = `
      <div class="msg-meta">
        <span class="msg-sender">${escapeHtml(msg.senderName)}</span>
        <span>(${escapeHtml(msg.senderRole)})</span>
        <span>${escapeHtml(time)}</span>
      </div>
      <div>${escapeHtml(msg.content)}</div>
    `;
    container.appendChild(div);
    container.scrollTop = container.scrollHeight;
  }

  function appendSystem(container, text) {
    const empty = container.querySelector(".empty-messages");
    if (empty) empty.remove();

    const div = document.createElement("div");
    div.className = "msg System";
    div.textContent = text;
    container.appendChild(div);
    container.scrollTop = container.scrollHeight;
  }

  function groupName(id) {
    return `conversation:${String(id).replace(/-/g, "")}`;
  }

  function shortId(id) {
    return String(id || "").slice(0, 8);
  }

  function formatSeconds(val) {
    if (val === null || val === undefined || Number.isNaN(Number(val))) return "--";
    return `${Number(val).toFixed(2)}s`;
  }

  function escapeHtml(s) {
    return String(s ?? "").replace(/[&<>"']/g, (c) => ({
      "&": "&amp;",
      "<": "&lt;",
      ">": "&gt;",
      '"': "&quot;",
      "'": "&#39;"
    }[c]));
  }

  /* ------------------------------------------------------------------------
     Event Bindings & Bootstrap
     ------------------------------------------------------------------------ */
  function bindEvents() {
    el.refreshConvBtn.addEventListener("click", loadConversations);
    el.createConvForm.addEventListener("submit", createConversation);
    el.custComposer.addEventListener("submit", (e) => sendAs("Customer", e));
    el.agentComposer.addEventListener("submit", (e) => sendAs("Agent", e));
    el.agentJoinBtn.addEventListener("click", agentJoin);
    el.closeConvBtn.addEventListener("click", closeConversation);
    el.refreshTelemetryBtn.addEventListener("click", loadTelemetry);

    el.filterButtons.forEach((btn) => {
      btn.addEventListener("click", () => {
        state.statusFilter = btn.getAttribute("data-status") || "";
        el.filterButtons.forEach((b) => b.classList.toggle("active", b === btn));
        loadConversations();
      });
    });
  }

  document.addEventListener("DOMContentLoaded", async () => {
    initThemeControls();
    bindEvents();
    syncSelectedUi();
    await initHubs();
    await loadConversations();
  });
})();
