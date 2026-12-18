/* ==========================================================================
   SupportChatSystem — Realtime Console Client (SignalR + REST + Telemetry)
   ========================================================================== */
(function () {
  "use strict";

  const state = {
    selectedConvId: null,
    selectedConversation: null,
    selectionVersion: 0,
    statusFilter: "",
    conversations: [],
    customerHub: null,
    agentHub: null,
    telemetryTimer: null,
    kpiValues: {
      totalMessages: null,
      customerMessages: null,
      agentMessages: null,
      firstResponseSeconds: null,
      durationSeconds: null
    },
    typingTimers: {
      Customer: null,
      Agent: null
    },
    typingHideTimers: {
      custPane: null,
      agentPane: null
    },
    isTypingSent: {
      Customer: false,
      Agent: false
    }
  };

  // DOM References
  const el = {
    globalHubPill: document.getElementById("globalHubPill"),
    globalHubDot: document.getElementById("globalHubDot"),
    globalHubText: document.getElementById("globalHubText"),
    themeToggleBtn: document.getElementById("themeToggleBtn"),
    accentButtons: document.querySelectorAll("[data-accent-choice]"),
    fxButtons: document.querySelectorAll("[data-fx-choice]"),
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
    copyConvIdBtn: document.getElementById("copyConvIdBtn"),
    copyConvIdText: document.getElementById("copyConvIdText"),
    custStatusPill: document.getElementById("custStatusPill"),
    custClosedBanner: document.getElementById("custClosedBanner"),
    custMessages: document.getElementById("custMessages"),
    custTypingIndicator: document.getElementById("custTypingIndicator"),
    custTypingText: document.getElementById("custTypingText"),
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
    agentTypingIndicator: document.getElementById("agentTypingIndicator"),
    agentTypingText: document.getElementById("agentTypingText"),
    agentComposer: document.getElementById("agentComposer"),
    agentInput: document.getElementById("agentInput"),
    agentSendBtn: document.getElementById("agentSendBtn"),

    copySummaryRouteBtn: document.getElementById("copySummaryRouteBtn"),
    copyEventsRouteBtn: document.getElementById("copyEventsRouteBtn"),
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
     Theme, Accent & FX Intensity Persistence
     ------------------------------------------------------------------------ */
  function initAppearanceControls() {
    const currentAccent = document.documentElement.getAttribute("data-accent") || "indigo";
    markActiveAccent(currentAccent);

    const currentFx = document.documentElement.getAttribute("data-fx") || "full";
    markActiveFx(currentFx);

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

    el.fxButtons.forEach((btn) => {
      btn.addEventListener("click", () => {
        const fx = btn.getAttribute("data-fx-choice");
        document.documentElement.setAttribute("data-fx", fx);
        markActiveFx(fx);
        try { localStorage.setItem("scs-fx", fx); } catch (_) {}
      });
    });
  }

  function markActiveAccent(accent) {
    el.accentButtons.forEach((btn) => {
      btn.classList.toggle("active", btn.getAttribute("data-accent-choice") === accent);
    });
  }

  function markActiveFx(fx) {
    el.fxButtons.forEach((btn) => {
      btn.classList.toggle("active", btn.getAttribute("data-fx-choice") === fx);
    });
  }

  function isMinimalFx() {
    return document.documentElement.getAttribute("data-fx") === "minimal"
      || (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
  }

  /* ------------------------------------------------------------------------
     Mouse-Follow Specular Radial Spotlight on Glass & Telemetry Cards
     ------------------------------------------------------------------------ */
  function initCardSpotlights() {
    const cards = document.querySelectorAll(".glass-card, .telemetry-card");
    cards.forEach((card) => {
      card.addEventListener("pointermove", (e) => {
        if (isMinimalFx()) return;
        const rect = card.getBoundingClientRect();
        const x = e.clientX - rect.left;
        const y = e.clientY - rect.top;
        card.style.setProperty("--mouse-x", `${x.toFixed(1)}px`);
        card.style.setProperty("--mouse-y", `${y.toFixed(1)}px`);
        card.style.setProperty("--spotlight-opacity", "1");
      });

      card.addEventListener("pointerleave", () => {
        card.style.setProperty("--spotlight-opacity", "0");
      });
    });
  }

  /* ------------------------------------------------------------------------
     Copy-to-Clipboard Pills with Inline Checkmark Feedback
     ------------------------------------------------------------------------ */
  async function copyWithFeedback(buttonEl, text, label) {
    if (!text) return;
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        await navigator.clipboard.writeText(text);
      } else {
        const ta = document.createElement("textarea");
        ta.value = text;
        ta.style.position = "fixed";
        ta.style.opacity = "0";
        document.body.appendChild(ta);
        ta.select();
        document.execCommand("copy");
        ta.remove();
      }

      buttonEl.classList.add("copied");
      clearTimeout(buttonEl._copyTimer);
      buttonEl._copyTimer = setTimeout(() => {
        buttonEl.classList.remove("copied");
      }, 1500);

      showToast("Copied", `${label}: ${text}`, "success");
    } catch (err) {
      showToast("Copy Failed", err.message || "Clipboard access denied.", "error");
    }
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
  function isHubConnected(hub) {
    return Boolean(hub && typeof window.signalR !== "undefined" && hub.state === window.signalR.HubConnectionState.Connected);
  }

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
    if (!hub || typeof window.signalR === "undefined") return "disconnected";
    switch (hub.state) {
      case window.signalR.HubConnectionState.Connected:
        return "connected";
      case window.signalR.HubConnectionState.Reconnecting:
      case window.signalR.HubConnectionState.Connecting:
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
    if (typeof window.signalR === "undefined") {
      updateHubBadges();
      showToast("SignalR Unavailable", "Could not load SignalR client library from CDN. REST polling still works.", "error");
      return;
    }

    state.customerHub = new window.signalR.HubConnectionBuilder()
      .withUrl("/hubs/chat")
      .withAutomaticReconnect()
      .build();

    state.agentHub = new window.signalR.HubConnectionBuilder()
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
        appendMessage(el.custMessages, m, "Realtime");
        if (m.senderRole === "Agent") hideTypingIndicator("custPane");
        scheduleTelemetryRefresh();
      }
    });

    state.agentHub.on("ReceiveMessage", (m) => {
      if (m.conversationId === state.selectedConvId) {
        appendMessage(el.agentMessages, m, "Realtime");
        if (m.senderRole === "Customer") hideTypingIndicator("agentPane");
        scheduleTelemetryRefresh();
      }
    });

    state.customerHub.on("Typing", (evt) => {
      if (!evt || evt.conversationId !== state.selectedConvId) return;
      if (evt.role === "Agent") {
        showTypingIndicator("custPane", `${evt.participantName || "Agent"} is typing...`, evt.isTyping);
      }
    });

    state.agentHub.on("Typing", (evt) => {
      if (!evt || evt.conversationId !== state.selectedConvId) return;
      if (evt.role === "Customer") {
        showTypingIndicator("agentPane", `${evt.participantName || "Customer"} is typing...`, evt.isTyping);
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
        state.selectedConversation = conv;
        appendSystem(el.agentMessages, `Joined as ${conv.agentName || conv.agentId} (${conv.status})`);
        syncSelectedUi();
        scheduleTelemetryRefresh();
        showToast("Agent Joined", `${conv.agentName || conv.agentId} is now Active on this session.`, "success");
      }
      loadConversations();
    });

    state.customerHub.on("ConversationClosed", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        hideAllTypingIndicators();
        appendSystem(el.custMessages, "Conversation closed");
        syncSelectedUi();
        scheduleTelemetryRefresh();
      }
      loadConversations();
    });

    state.agentHub.on("ConversationClosed", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        hideAllTypingIndicators();
        appendSystem(el.agentMessages, "Conversation closed");
        syncSelectedUi();
        scheduleTelemetryRefresh();
        showToast("Session Closed", `Conversation ${shortId(conv.id)} is now Closed.`, "info");
      }
      loadConversations();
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

  function getActiveCustomerIdentity() {
    const conv = state.selectedConversation;
    return {
      id: (conv && conv.customerId) || el.custId.value.trim() || "CUS01",
      name: (conv && conv.customerName) || el.custName.value.trim() || "Customer"
    };
  }

  function getActiveAgentIdentity() {
    return {
      id: el.agentId.value.trim() || "AGT01",
      name: el.agentName.value.trim() || "Agent"
    };
  }

  async function joinHubGroups(convId) {
    const cust = getActiveCustomerIdentity();
    const agent = getActiveAgentIdentity();
    const tasks = [];

    if (isHubConnected(state.customerHub)) {
      tasks.push(state.customerHub.invoke("JoinConversationGroup", convId, cust.id, cust.name, "Customer"));
    }
    if (isHubConnected(state.agentHub)) {
      tasks.push(state.agentHub.invoke("JoinConversationGroup", convId, agent.id, agent.name, "Agent"));
    }

    if (tasks.length > 0) {
      await Promise.all(tasks);
    }
  }

  async function leaveHubGroups(convId) {
    const tasks = [];
    if (isHubConnected(state.customerHub)) {
      tasks.push(state.customerHub.invoke("LeaveConversationGroup", convId));
    }
    if (isHubConnected(state.agentHub)) {
      tasks.push(state.agentHub.invoke("LeaveConversationGroup", convId));
    }
    if (tasks.length > 0) {
      await Promise.allSettled(tasks);
    }
  }

  /* ------------------------------------------------------------------------
     Typing Indicators (SignalR SendTyping / Typing)
     ------------------------------------------------------------------------ */
  function showTypingIndicator(paneKey, text, isTyping) {
    const indicator = paneKey === "custPane" ? el.custTypingIndicator : el.agentTypingIndicator;
    const textNode = paneKey === "custPane" ? el.custTypingText : el.agentTypingText;

    clearTimeout(state.typingHideTimers[paneKey]);
    if (!isTyping) {
      indicator.classList.add("hidden");
      return;
    }

    textNode.textContent = text;
    indicator.classList.remove("hidden");
    state.typingHideTimers[paneKey] = setTimeout(() => {
      indicator.classList.add("hidden");
    }, 2600);
  }

  function hideTypingIndicator(paneKey) {
    clearTimeout(state.typingHideTimers[paneKey]);
    const indicator = paneKey === "custPane" ? el.custTypingIndicator : el.agentTypingIndicator;
    indicator.classList.add("hidden");
  }

  function hideAllTypingIndicators() {
    hideTypingIndicator("custPane");
    hideTypingIndicator("agentPane");
  }

  function notifyTyping(role, active) {
    if (!state.selectedConvId || !state.selectedConversation || state.selectedConversation.status === "Closed") {
      return;
    }

    const isCustomer = role === "Customer";
    const hub = isCustomer ? state.customerHub : state.agentHub;
    if (!isHubConnected(hub)) return;

    const identity = isCustomer ? getActiveCustomerIdentity() : getActiveAgentIdentity();

    if (active) {
      if (!state.isTypingSent[role]) {
        state.isTypingSent[role] = true;
        hub.invoke("SendTyping", state.selectedConvId, identity.id, identity.name, role, true).catch(() => {});
      }
      clearTimeout(state.typingTimers[role]);
      state.typingTimers[role] = setTimeout(() => {
        notifyTyping(role, false);
      }, 1600);
    } else {
      clearTimeout(state.typingTimers[role]);
      if (state.isTypingSent[role]) {
        state.isTypingSent[role] = false;
        hub.invoke("SendTyping", state.selectedConvId, identity.id, identity.name, role, false).catch(() => {});
      }
    }
  }

  /* ------------------------------------------------------------------------
     REST Calls: Conversations, Messages, Summary, Events
     ------------------------------------------------------------------------ */
  async function loadConversations(options) {
    const autoSelect = !(options && options.autoSelect === false);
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

      if (autoSelect && !state.selectedConvId && state.conversations.length > 0) {
        await selectConversation(state.conversations[0].id);
      }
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

    state.conversations.forEach((c, idx) => {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "conv-item" + (c.id === state.selectedConvId ? " selected" : "");
      item.style.setProperty("--stagger-idx", String(Math.min(idx, 10)));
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
    });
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
      await loadConversations({ autoSelect: false });
      await selectConversation(payload.id);
    } catch (err) {
      showToast("Network Error", err.message, "error");
    } finally {
      el.createConvBtn.disabled = false;
    }
  }

  async function selectConversation(id) {
    const version = ++state.selectionVersion;
    const previousId = state.selectedConvId;
    state.selectedConvId = id;
    hideAllTypingIndicators();

    try {
      if (previousId && previousId !== id) {
        await leaveHubGroups(previousId);
        if (version !== state.selectionVersion) return;
      }

      const [detailRes, msgRes] = await Promise.all([
        fetch(`/conversations/${id}`),
        fetch(`/conversations/${id}/messages`)
      ]);
      if (version !== state.selectionVersion) return;

      if (detailRes.ok) {
        state.selectedConversation = await detailRes.json();
      } else {
        state.selectedConversation = state.conversations.find((c) => c.id === id) || null;
      }
      if (version !== state.selectionVersion) return;

      clearMessages(el.custMessages);
      clearMessages(el.agentMessages);

      if (msgRes.ok) {
        const history = await msgRes.json();
        if (version !== state.selectionVersion) return;
        if (history.length === 0) {
          appendSystem(el.custMessages, `Connected to ${groupName(id)}`);
          appendSystem(el.agentMessages, `Connected to ${groupName(id)}`);
        } else {
          for (const m of history) {
            appendMessage(el.custMessages, m, "Persisted");
            appendMessage(el.agentMessages, m, "Persisted");
          }
        }
      }

      await joinHubGroups(id);
      if (version !== state.selectionVersion) return;

      syncSelectedUi();
      renderConversationList();
      await loadTelemetry();
    } catch (err) {
      if (version === state.selectionVersion) {
        showToast("Failed to Open Session", err.message, "error");
      }
    }
  }

  async function agentJoin() {
    if (!state.selectedConvId) return;
    if (!isHubConnected(state.agentHub)) {
      showToast("Hub Disconnected", "Agent SignalR hub is not connected.", "error");
      return;
    }

    const agent = getActiveAgentIdentity();
    if (!agent.id || !agent.name) {
      showToast("Missing Agent Identity", "Enter both Agent ID and Agent Name.", "error");
      return;
    }

    try {
      await state.agentHub.invoke("AgentJoinConversation", state.selectedConvId, agent.id, agent.name);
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
    if (!isHubConnected(hub)) {
      showToast("Hub Disconnected", `${role} SignalR hub is not connected.`, "error");
      return;
    }

    const identity = isCustomer ? getActiveCustomerIdentity() : getActiveAgentIdentity();

    try {
      notifyTyping(role, false);
      await hub.invoke("SendMessage", state.selectedConvId, identity.id, identity.name, role, content);
      input.value = "";
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Send Failed", err.message, "error");
    }
  }

  async function closeConversation() {
    if (!state.selectedConvId) return;
    if (!isHubConnected(state.agentHub)) {
      showToast("Hub Disconnected", "Agent SignalR hub is not connected.", "error");
      return;
    }

    const closedBy = el.agentId.value.trim() || "AGT01";
    try {
      notifyTyping("Customer", false);
      notifyTyping("Agent", false);
      await state.agentHub.invoke("CloseConversation", state.selectedConvId, closedBy);
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Close Failed", err.message, "error");
    }
  }

  /* ------------------------------------------------------------------------
     Telemetry: /summary + /events + Persisted Reconciliation + KPI Animation
     ------------------------------------------------------------------------ */
  function scheduleTelemetryRefresh() {
    if (state.telemetryTimer) clearTimeout(state.telemetryTimer);
    // Allow HistoryWorker a brief window to consume RabbitMQ & persist to PostgreSQL
    state.telemetryTimer = setTimeout(async () => {
      await Promise.all([
        loadTelemetry(),
        loadConversations(),
        reconcilePersistedMessages()
      ]);
    }, 550);
  }

  async function reconcilePersistedMessages() {
    const id = state.selectedConvId;
    if (!id) return;
    try {
      const res = await fetch(`/conversations/${id}/messages`);
      if (!res.ok || state.selectedConvId !== id) return;
      const persisted = await res.json();
      if (!Array.isArray(persisted) || state.selectedConvId !== id) return;
      for (const m of persisted) {
        markMessagePersisted(el.custMessages, m.id);
        markMessagePersisted(el.agentMessages, m.id);
      }
    } catch (_) {
      // Non-fatal reconciliation retry will occur on next refresh
    }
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

      if (state.selectedConvId !== id) return;

      if (summaryRes.ok) {
        const s = await summaryRes.json();
        if (state.selectedConvId !== id) return;
        animateKpi(el.kpiTotalMessages, "totalMessages", Number(s.totalMessages ?? 0), false);
        animateKpi(el.kpiCustomerMessages, "customerMessages", Number(s.customerMessages ?? 0), false);
        animateKpi(el.kpiAgentMessages, "agentMessages", Number(s.agentMessages ?? 0), false);
        animateKpi(el.kpiFirstResponse, "firstResponseSeconds", s.firstResponseSeconds, true);
        animateKpi(el.kpiDuration, "durationSeconds", s.durationSeconds, true);
      }

      if (eventsRes.ok) {
        const events = await eventsRes.json();
        if (state.selectedConvId !== id) return;
        renderAuditEvents(Array.isArray(events) ? events : []);
      }

      el.telemetrySyncLabel.textContent = `synced ${new Date().toLocaleTimeString()}`;
    } catch (err) {
      if (state.selectedConvId === id) {
        el.telemetrySyncLabel.textContent = "sync error";
        showToast("Telemetry Sync Error", err.message, "error");
      }
    }
  }

  function animateKpi(targetEl, key, rawNext, isSeconds) {
    const nextVal = (rawNext === null || rawNext === undefined || Number.isNaN(Number(rawNext)))
      ? null
      : Number(rawNext);
    const prevVal = state.kpiValues[key];
    state.kpiValues[key] = nextVal;

    const tile = targetEl.closest(".kpi-tile");
    const format = (v) => (v === null ? "--" : (isSeconds ? `${v.toFixed(2)}s` : String(Math.round(v))));

    if (nextVal === null) {
      targetEl.textContent = "--";
      return;
    }

    const changed = prevVal !== null && prevVal !== nextVal;
    if (changed && tile && !isMinimalFx()) {
      tile.classList.remove("kpi-pulse");
      void tile.offsetWidth;
      tile.classList.add("kpi-pulse");
      setTimeout(() => tile.classList.remove("kpi-pulse"), 650);
    }

    if (prevVal === null || prevVal === nextVal || isMinimalFx()) {
      targetEl.textContent = format(nextVal);
      return;
    }

    const startVal = prevVal;
    const delta = nextVal - startVal;
    const duration = 360;
    const startTime = performance.now();

    if (targetEl._rafId) cancelAnimationFrame(targetEl._rafId);
    function tick(now) {
      const progress = Math.min(1, (now - startTime) / duration);
      const eased = 1 - Math.pow(1 - progress, 3);
      const current = startVal + delta * eased;
      targetEl.textContent = format(current);
      if (progress < 1) {
        targetEl._rafId = requestAnimationFrame(tick);
      } else {
        targetEl.textContent = format(nextVal);
        targetEl._rafId = null;
      }
    }
    targetEl._rafId = requestAnimationFrame(tick);
  }

  function renderAuditEvents(events) {
    el.eventCountLabel.textContent = `${events.length} event${events.length === 1 ? "" : "s"}`;
    el.auditStream.innerHTML = "";

    if (events.length === 0) {
      el.auditStream.innerHTML = `<div class="audit-empty mono">No events persisted yet for this conversation.</div>`;
      return;
    }

    events.forEach((ev, idx) => {
      const row = document.createElement("div");
      row.className = "audit-row";
      row.style.setProperty("--stagger-idx", String(Math.min(idx, 12)));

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
    });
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
    const isWaiting = hasSelection && conv.status === "Waiting";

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
      el.copyConvIdText.textContent = shortId(conv.id);
      el.copyConvIdBtn.classList.remove("hidden");
      el.custStatusPill.textContent = conv.status;
      el.custStatusPill.className = `status-pill ${conv.status}`;
    } else {
      el.custSessionStrip.querySelector(".session-strip-text").textContent =
        "Select or create a conversation to connect.";
      el.copyConvIdBtn.classList.add("hidden");
      el.custStatusPill.className = "status-pill hidden";
    }

    el.custClosedBanner.classList.toggle("hidden", !isClosed);
    el.agentClosedBanner.classList.toggle("hidden", !isClosed);

    el.custInput.disabled = !hasSelection || isClosed;
    el.custSendBtn.disabled = !hasSelection || isClosed;
    el.agentInput.disabled = !hasSelection || isClosed;
    el.agentSendBtn.disabled = !hasSelection || isClosed;
    el.agentJoinBtn.disabled = !hasSelection || !isWaiting;
    el.closeConvBtn.disabled = !hasSelection || isClosed;
  }

  function clearMessages(container) {
    container.innerHTML = "";
  }

  function deliveryBadgeHtml(status) {
    if (status === "Persisted") {
      return `<span class="msg-delivery persisted" title="Persisted to PostgreSQL by HistoryWorker"><svg width="10" height="10" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12"/></svg><span>Persisted</span></span>`;
    }
    return `<span class="msg-delivery realtime" title="Delivered realtime via SignalR, awaiting HistoryWorker persistence"><svg width="9" height="9" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="9"/></svg><span>Realtime</span></span>`;
  }

  function markMessagePersisted(container, msgId) {
    if (!msgId) return;
    const existing = container.querySelector(`[data-msg-id="${CSS.escape(String(msgId))}"]`);
    if (!existing) return;
    const badge = existing.querySelector(".msg-delivery");
    if (badge && !badge.classList.contains("persisted")) {
      badge.outerHTML = deliveryBadgeHtml("Persisted");
    }
  }

  function appendMessage(container, msg, deliveryStatus = "Realtime") {
    const empty = container.querySelector(".empty-messages");
    if (empty) empty.remove();

    const effectiveStatus = msg.persistedAt ? "Persisted" : deliveryStatus;
    if (msg.id) {
      const existing = container.querySelector(`[data-msg-id="${CSS.escape(String(msg.id))}"]`);
      if (existing) {
        if (effectiveStatus === "Persisted") {
          markMessagePersisted(container, msg.id);
        }
        return;
      }
    }

    const div = document.createElement("div");
    div.className = `msg ${escapeHtml(msg.senderRole)}`;
    if (msg.id) {
      div.setAttribute("data-msg-id", String(msg.id));
    }
    const time = msg.sentAt ? new Date(msg.sentAt).toLocaleTimeString() : "";

    div.innerHTML = `
      <div class="msg-meta">
        <span class="msg-sender">${escapeHtml(msg.senderName)}</span>
        <span>(${escapeHtml(msg.senderRole)})</span>
        <span>${escapeHtml(time)}</span>
        ${deliveryBadgeHtml(effectiveStatus)}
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
    el.refreshTelemetryBtn.addEventListener("click", async () => {
      await Promise.all([loadTelemetry(), reconcilePersistedMessages()]);
    });

    el.custInput.addEventListener("input", () => {
      notifyTyping("Customer", el.custInput.value.trim().length > 0);
    });
    el.custInput.addEventListener("blur", () => notifyTyping("Customer", false));

    el.agentInput.addEventListener("input", () => {
      notifyTyping("Agent", el.agentInput.value.trim().length > 0);
    });
    el.agentInput.addEventListener("blur", () => notifyTyping("Agent", false));

    el.globalHubPill.addEventListener("click", () => {
      copyWithFeedback(el.globalHubPill, `${window.location.origin}/hubs/chat`, "SignalR Hub URL");
    });

    el.copyConvIdBtn.addEventListener("click", () => {
      if (!state.selectedConvId) return;
      copyWithFeedback(el.copyConvIdBtn, state.selectedConvId, "Conversation ID");
    });

    el.copySummaryRouteBtn.addEventListener("click", () => {
      const id = state.selectedConvId || "{id}";
      copyWithFeedback(el.copySummaryRouteBtn, `${window.location.origin}/conversations/${id}/summary`, "Summary Endpoint");
    });

    el.copyEventsRouteBtn.addEventListener("click", () => {
      const id = state.selectedConvId || "{id}";
      copyWithFeedback(el.copyEventsRouteBtn, `${window.location.origin}/conversations/${id}/events`, "Events Endpoint");
    });

    el.filterButtons.forEach((btn) => {
      btn.addEventListener("click", () => {
        state.statusFilter = btn.getAttribute("data-status") || "";
        el.filterButtons.forEach((b) => b.classList.toggle("active", b === btn));
        loadConversations();
      });
    });
  }

  document.addEventListener("DOMContentLoaded", async () => {
    initAppearanceControls();
    initCardSpotlights();
    bindEvents();
    syncSelectedUi();
    await initHubs();
    await loadConversations();
  });
})();
