/* ==========================================================================
   SupportChatSystem — Enterprise Customer Support Portal
   JWT Auth + RBAC Workspaces + SignalR Realtime + CSAT + Overview Telemetry
   ========================================================================== */
(function () {
  "use strict";

  const TOKEN_KEY = "scs-jwt";

  const state = {
    token: null,
    user: null, // { id, email, fullName, role, department, createdAt, lastLoginAt }
    adminMode: "monitor", // "monitor" | "sandbox"
    agentTelemetryOpen: false,

    selectedConvId: null,
    selectedConversation: null,
    selectionVersion: 0,
    statusFilter: "", // "" | "Waiting" | "Active" | "Closed" | "MyActive"
    searchQuery: "",
    categoryFilter: "",
    priorityFilter: "",
    searchDebounceTimer: null,
    conversations: [],
    agents: [],
    notesOpen: false,
    notes: [],

    customerHub: null,
    agentHub: null,
    telemetryTimer: null,

    csatRating: 0,

    kpiValues: {
      totalMessages: null,
      customerMessages: null,
      agentMessages: null,
      firstResponseSeconds: null,
      durationSeconds: null
    },
    typingTimers: { Customer: null, Agent: null },
    typingHideTimers: { custPane: null, agentPane: null },
    isTypingSent: { Customer: false, Agent: false }
  };

  // DOM References
  const el = {
    // Nav & Appearance
    navAuthDivider: document.getElementById("navAuthDivider"),
    globalHubPill: document.getElementById("globalHubPill"),
    globalHubDot: document.getElementById("globalHubDot"),
    globalHubText: document.getElementById("globalHubText"),
    navUserChip: document.getElementById("navUserChip"),
    navUserAvatar: document.getElementById("navUserAvatar"),
    navUserName: document.getElementById("navUserName"),
    navUserRole: document.getElementById("navUserRole"),
    logoutBtn: document.getElementById("logoutBtn"),
    navSwaggerLink: document.getElementById("navSwaggerLink"),
    navRabbitLink: document.getElementById("navRabbitLink"),
    themeToggleBtn: document.getElementById("themeToggleBtn"),
    accentButtons: document.querySelectorAll("[data-accent-choice]"),
    fxButtons: document.querySelectorAll("[data-fx-choice]"),

    // Auth Gate
    authGate: document.getElementById("authGate"),
    tabLogin: document.getElementById("tabLogin"),
    tabRegister: document.getElementById("tabRegister"),
    authError: document.getElementById("authError"),
    authErrorText: document.getElementById("authErrorText"),
    loginForm: document.getElementById("loginForm"),
    loginEmail: document.getElementById("loginEmail"),
    loginPassword: document.getElementById("loginPassword"),
    loginSubmitBtn: document.getElementById("loginSubmitBtn"),
    registerForm: document.getElementById("registerForm"),
    regFullName: document.getElementById("regFullName"),
    regEmail: document.getElementById("regEmail"),
    regPassword: document.getElementById("regPassword"),
    registerSubmitBtn: document.getElementById("registerSubmitBtn"),
    demoButtons: document.querySelectorAll(".demo-pill"),

    // App Shell & Admin Overview
    appShell: document.getElementById("appShell"),
    adminOverviewSection: document.getElementById("adminOverviewSection"),
    adminModeMonitor: document.getElementById("adminModeMonitor"),
    adminModeSandbox: document.getElementById("adminModeSandbox"),
    refreshOverviewBtn: document.getElementById("refreshOverviewBtn"),
    ovWaiting: document.getElementById("ovWaiting"),
    ovActive: document.getElementById("ovActive"),
    ovClosed: document.getElementById("ovClosed"),
    ovMessages: document.getElementById("ovMessages"),
    ovAvgResponse: document.getElementById("ovAvgResponse"),
    ovAvgRating: document.getElementById("ovAvgRating"),
    ovOnlineAgentsLabel: document.getElementById("ovOnlineAgentsLabel"),
    agentsStrip: document.getElementById("agentsStrip"),
    openAddAgentBtn: document.getElementById("openAddAgentBtn"),
    addAgentPanel: document.getElementById("addAgentPanel"),
    closeAddAgentBtn: document.getElementById("closeAddAgentBtn"),
    addAgentError: document.getElementById("addAgentError"),
    addAgentErrorText: document.getElementById("addAgentErrorText"),
    addAgentForm: document.getElementById("addAgentForm"),
    newAgentFullName: document.getElementById("newAgentFullName"),
    newAgentEmail: document.getElementById("newAgentEmail"),
    newAgentPassword: document.getElementById("newAgentPassword"),
    newAgentDepartment: document.getElementById("newAgentDepartment"),
    cancelAddAgentBtn: document.getElementById("cancelAddAgentBtn"),
    addAgentSubmitBtn: document.getElementById("addAgentSubmitBtn"),

    // Console Grid & Queue
    consoleGrid: document.getElementById("consoleGrid"),
    cardQueue: document.getElementById("cardQueue"),
    queueTitle: document.getElementById("queueTitle"),
    queueSubtitle: document.getElementById("queueSubtitle"),
    convCountChip: document.getElementById("convCountChip"),
    refreshConvBtn: document.getElementById("refreshConvBtn"),
    filterBar: document.getElementById("filterBar"),
    convSearchInput: document.getElementById("convSearchInput"),
    convSearchClearBtn: document.getElementById("convSearchClearBtn"),
    convCategoryFilter: document.getElementById("convCategoryFilter"),
    convPriorityFilter: document.getElementById("convPriorityFilter"),
    createConvForm: document.getElementById("createConvForm"),
    sandboxCustIdentityRow: document.getElementById("sandboxCustIdentityRow"),
    custId: document.getElementById("custId"),
    custName: document.getElementById("custName"),
    subject: document.getElementById("subject"),
    ticketCategory: document.getElementById("ticketCategory"),
    ticketPriority: document.getElementById("ticketPriority"),
    createConvBtn: document.getElementById("createConvBtn"),
    createConvBtnLabel: document.getElementById("createConvBtnLabel"),
    convList: document.getElementById("convList"),

    // Customer Pane
    cardCustomer: document.getElementById("cardCustomer"),
    custPaneTitle: document.getElementById("custPaneTitle"),
    custHubState: document.getElementById("custHubState"),
    custGroupTag: document.getElementById("custGroupTag"),
    custSessionStrip: document.getElementById("custSessionStrip"),
    custSessionText: document.getElementById("custSessionText"),
    custTicketBadges: document.getElementById("custTicketBadges"),
    custCatChip: document.getElementById("custCatChip"),
    custPriChip: document.getElementById("custPriChip"),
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

    // CSAT Rating Card
    csatCard: document.getElementById("csatCard"),
    csatStatusLabel: document.getElementById("csatStatusLabel"),
    csatFormWrap: document.getElementById("csatFormWrap"),
    csatStars: document.getElementById("csatStars"),
    csatStarBtns: document.querySelectorAll(".star-btn"),
    csatComment: document.getElementById("csatComment"),
    csatSubmitBtn: document.getElementById("csatSubmitBtn"),
    csatSubmittedView: document.getElementById("csatSubmittedView"),
    csatReadonlyStars: document.getElementById("csatReadonlyStars"),
    csatReadonlyComment: document.getElementById("csatReadonlyComment"),

    // Agent Pane
    cardAgent: document.getElementById("cardAgent"),
    agentPaneTitle: document.getElementById("agentPaneTitle"),
    agentHubState: document.getElementById("agentHubState"),
    agentGroupTag: document.getElementById("agentGroupTag"),
    toggleNotesBtn: document.getElementById("toggleNotesBtn"),
    notesCountBadge: document.getElementById("notesCountBadge"),
    toggleTelemetryBtn: document.getElementById("toggleTelemetryBtn"),
    agentMetaCustomer: document.getElementById("agentMetaCustomer"),
    agentMetaSubject: document.getElementById("agentMetaSubject"),
    agentMetaCat: document.getElementById("agentMetaCat"),
    agentMetaPri: document.getElementById("agentMetaPri"),
    agentMetaRating: document.getElementById("agentMetaRating"),
    agentCopyConvIdBtn: document.getElementById("agentCopyConvIdBtn"),
    agentCopyConvIdText: document.getElementById("agentCopyConvIdText"),
    agentStatusPill: document.getElementById("agentStatusPill"),
    sandboxAgentInputs: document.getElementById("sandboxAgentInputs"),
    agentId: document.getElementById("agentId"),
    agentName: document.getElementById("agentName"),
    agentJoinBtn: document.getElementById("agentJoinBtn"),
    closeConvBtn: document.getElementById("closeConvBtn"),
    reopenConvBtn: document.getElementById("reopenConvBtn"),
    exportTxtBtn: document.getElementById("exportTxtBtn"),
    exportJsonBtn: document.getElementById("exportJsonBtn"),
    transferControlsWrap: document.getElementById("transferControlsWrap"),
    transferAgentSelect: document.getElementById("transferAgentSelect"),
    transferConvBtn: document.getElementById("transferConvBtn"),
    notesDrawer: document.getElementById("notesDrawer"),
    closeNotesDrawerBtn: document.getElementById("closeNotesDrawerBtn"),
    notesList: document.getElementById("notesList"),
    noteForm: document.getElementById("noteForm"),
    noteInput: document.getElementById("noteInput"),
    noteSubmitBtn: document.getElementById("noteSubmitBtn"),
    agentClosedBanner: document.getElementById("agentClosedBanner"),
    agentMessages: document.getElementById("agentMessages"),
    agentTypingIndicator: document.getElementById("agentTypingIndicator"),
    agentTypingText: document.getElementById("agentTypingText"),
    quickRepliesBar: document.getElementById("quickRepliesBar"),
    quickChips: document.querySelectorAll(".quick-chip"),
    agentComposer: document.getElementById("agentComposer"),
    agentInput: document.getElementById("agentInput"),
    agentSendBtn: document.getElementById("agentSendBtn"),

    // Telemetry Panel
    telemetryCard: document.getElementById("telemetryCard"),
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
     Authenticated Fetch Wrapper
     ------------------------------------------------------------------------ */
  async function apiFetch(url, options = {}) {
    const headers = Object.assign({}, options.headers || {});
    if (state.token) {
      headers["Authorization"] = `Bearer ${state.token}`;
    }
    const res = await fetch(url, Object.assign({}, options, { headers }));
    if (res.status === 401 && !url.startsWith("/auth/login") && !url.startsWith("/auth/register")) {
      await handleLogout(false);
      showToast("Phiên đăng nhập hết hạn", "Vui lòng đăng nhập lại.", "error");
    }
    return res;
  }

  /* ------------------------------------------------------------------------
     Theme, Accent, FX Intensity & Spotlights
     ------------------------------------------------------------------------ */
  function initAppearanceControls() {
    markActiveAccent(document.documentElement.getAttribute("data-accent") || "indigo");
    markActiveFx(document.documentElement.getAttribute("data-fx") || "full");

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

  function initCardSpotlights() {
    const cards = document.querySelectorAll(".glass-card, .telemetry-card");
    cards.forEach((card) => {
      card.addEventListener("pointermove", (e) => {
        if (isMinimalFx()) return;
        const rect = card.getBoundingClientRect();
        card.style.setProperty("--mouse-x", `${(e.clientX - rect.left).toFixed(1)}px`);
        card.style.setProperty("--mouse-y", `${(e.clientY - rect.top).toFixed(1)}px`);
        card.style.setProperty("--spotlight-opacity", "1");
      });
      card.addEventListener("pointerleave", () => {
        card.style.setProperty("--spotlight-opacity", "0");
      });
    });
  }

  /* ------------------------------------------------------------------------
     Copy Pills & Toasts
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
      buttonEl._copyTimer = setTimeout(() => buttonEl.classList.remove("copied"), 1500);
      showToast("Đã sao chép", `${label}: ${text}`, "success");
    } catch (err) {
      showToast("Sao chép thất bại", err.message || "Không thể truy cập bộ nhớ tạm.", "error");
    }
  }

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
     Auth Gate Logic (Login, Register, Demo 1-Click, Startup Verify, Logout)
     ------------------------------------------------------------------------ */
  function showAuthError(msg) {
    if (!msg) {
      el.authError.classList.add("hidden");
      el.authErrorText.textContent = "";
      return;
    }
    el.authErrorText.textContent = msg;
    el.authError.classList.remove("hidden");
  }

  function switchAuthTab(mode) {
    showAuthError("");
    const isLogin = mode === "login";
    el.tabLogin.classList.toggle("active", isLogin);
    el.tabLogin.setAttribute("aria-selected", String(isLogin));
    el.tabRegister.classList.toggle("active", !isLogin);
    el.tabRegister.setAttribute("aria-selected", String(!isLogin));
    el.loginForm.classList.toggle("hidden", !isLogin);
    el.registerForm.classList.toggle("hidden", isLogin);
  }

  async function loginWithCredentials(email, password) {
    showAuthError("");
    setAuthBusy(true);
    try {
      const res = await fetch("/auth/login", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ email, password })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        showAuthError(data.message || `Đăng nhập thất bại (HTTP ${res.status}).`);
        return;
      }
      saveSession(data.accessToken, data.user);
      showToast("Đăng nhập thành công", `Chào mừng ${data.user.fullName} (${data.user.role}).`, "success");
      await enterApp();
    } catch (err) {
      showAuthError(err.message || "Không thể kết nối máy chủ.");
    } finally {
      setAuthBusy(false);
    }
  }

  async function handleRegister(event) {
    event.preventDefault();
    showAuthError("");
    const fullName = el.regFullName.value.trim();
    const email = el.regEmail.value.trim();
    const password = el.regPassword.value;

    if (!fullName || !email || password.length < 6) {
      showAuthError("Vui lòng nhập đầy đủ họ tên, email và mật khẩu (>= 6 ký tự).");
      return;
    }

    setAuthBusy(true);
    try {
      const res = await fetch("/auth/register", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ fullName, email, password })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        showAuthError(data.message || `Đăng ký thất bại (HTTP ${res.status}).`);
        return;
      }
      saveSession(data.accessToken, data.user);
      el.registerForm.reset();
      showToast("Đăng ký thành công", `Tài khoản ${data.user.email} đã sẵn sàng.`, "success");
      await enterApp();
    } catch (err) {
      showAuthError(err.message || "Không thể kết nối máy chủ.");
    } finally {
      setAuthBusy(false);
    }
  }

  function setAuthBusy(busy) {
    el.loginSubmitBtn.disabled = busy;
    el.registerSubmitBtn.disabled = busy;
    el.demoButtons.forEach((b) => { b.disabled = busy; });
  }

  function saveSession(token, user) {
    state.token = token;
    state.user = user;
    try { localStorage.setItem(TOKEN_KEY, token); } catch (_) {}
  }

  async function tryRestoreSession() {
    let saved = null;
    try { saved = localStorage.getItem(TOKEN_KEY); } catch (_) {}
    if (!saved) {
      showAuthGate();
      return;
    }

    state.token = saved;
    try {
      const res = await fetch("/auth/me", {
        headers: { Authorization: `Bearer ${saved}` }
      });
      if (!res.ok) {
        clearSession();
        showAuthGate();
        return;
      }
      state.user = await res.json();
      await enterApp();
    } catch (_) {
      clearSession();
      showAuthGate();
    }
  }

  function clearSession() {
    state.token = null;
    state.user = null;
    try { localStorage.removeItem(TOKEN_KEY); } catch (_) {}
  }

  function showAuthGate() {
    el.authGate.classList.remove("hidden");
    el.appShell.classList.add("hidden");
    el.navUserChip.classList.add("hidden");
    el.globalHubPill.classList.add("hidden");
    el.navAuthDivider.classList.add("hidden");
    el.navSwaggerLink.classList.add("hidden");
    el.navRabbitLink.classList.add("hidden");
    el.addAgentPanel.classList.add("hidden");
    el.notesDrawer.classList.add("hidden");
  }

  async function handleLogout(notify = true) {
    await stopHubs();
    clearSession();
    state.selectedConvId = null;
    state.selectedConversation = null;
    state.conversations = [];
    state.agents = [];
    state.statusFilter = "";
    state.searchQuery = "";
    state.categoryFilter = "";
    state.priorityFilter = "";
    state.csatRating = 0;
    state.agentTelemetryOpen = false;
    state.notesOpen = false;
    state.notes = [];
    state.adminMode = "monitor";
    el.convSearchInput.value = "";
    el.convSearchClearBtn.classList.add("hidden");
    el.convCategoryFilter.value = "";
    el.convPriorityFilter.value = "";
    el.toggleNotesBtn.classList.remove("active");
    el.notesCountBadge.textContent = "0";
    hideAllTypingIndicators();
    showAuthGate();
    if (notify) {
      showToast("Đã đăng xuất", "Bạn đã thoát khỏi phiên làm việc.", "info");
    }
  }

  /* ------------------------------------------------------------------------
     Role-Based Workspace Configuration
     ------------------------------------------------------------------------ */
  function isCustomerRole() { return state.user && state.user.role === "Customer"; }
  function isAgentRole() { return state.user && state.user.role === "Agent"; }
  function isAdminRole() { return state.user && state.user.role === "Admin"; }
  function isSandboxMode() { return isAdminRole() && state.adminMode === "sandbox"; }

  async function enterApp() {
    if (!state.user) return;

    // Update Nav Capsule
    el.authGate.classList.add("hidden");
    el.appShell.classList.remove("hidden");
    el.navUserChip.classList.remove("hidden");
    el.globalHubPill.classList.remove("hidden");
    el.navAuthDivider.classList.remove("hidden");

    el.navUserAvatar.textContent = getInitials(state.user.fullName);
    el.navUserName.textContent = state.user.fullName;
    const roleLower = String(state.user.role || "Customer").toLowerCase();
    el.navUserRole.textContent = roleLabelVi(state.user.role);
    el.navUserRole.className = `role-badge role-${roleLower} mono`;

    // API Docs & RabbitMQ links only for Agent/Admin
    el.navSwaggerLink.classList.toggle("hidden", isCustomerRole());
    el.navRabbitLink.classList.toggle("hidden", isCustomerRole());

    // Pre-fill sandbox identities with sensible defaults
    if (isAdminRole()) {
      el.custId.value = "khachhang@gmail.com";
      el.custName.value = "Nguyen Van A";
      el.agentId.value = state.user.email;
      el.agentName.value = state.user.fullName;
    }

    state.selectedConvId = null;
    state.selectedConversation = null;
    state.statusFilter = "";
    state.searchQuery = "";
    state.categoryFilter = "";
    state.priorityFilter = "";
    state.adminMode = "monitor";
    state.agentTelemetryOpen = false;
    state.notesOpen = false;
    state.notes = [];
    el.convSearchInput.value = "";
    el.convSearchClearBtn.classList.add("hidden");
    el.convCategoryFilter.value = "";
    el.convPriorityFilter.value = "";
    el.notesDrawer.classList.add("hidden");
    el.toggleNotesBtn.classList.remove("active");
    el.notesCountBadge.textContent = "0";
    toggleAddAgentPanel(false);

    applyRoleLayout();
    buildFilterTabs();
    syncSelectedUi();

    await initHubs();
    await loadConversations();

    if (isAdminRole()) {
      await loadAdminOverview();
    } else if (isAgentRole()) {
      await loadAgentsDirectory();
    }
  }

  function applyRoleLayout() {
    const cust = isCustomerRole();
    const agent = isAgentRole();
    const admin = isAdminRole();
    const sandbox = isSandboxMode();

    // Admin Overview section
    el.adminOverviewSection.classList.toggle("hidden", !admin);
    el.adminModeMonitor.classList.toggle("active", !sandbox);
    el.adminModeSandbox.classList.toggle("active", sandbox);

    // Console grid columns
    el.consoleGrid.classList.remove("mode-single", "mode-dual");
    el.consoleGrid.classList.add(sandbox ? "mode-dual" : "mode-single");

    // Queue Card
    if (cust) {
      el.queueTitle.textContent = "Yêu Cầu Hỗ Trợ Của Tôi";
      el.queueSubtitle.textContent = "GET /conversations?mine=true";
      el.createConvForm.classList.remove("hidden");
      el.sandboxCustIdentityRow.classList.add("hidden");
      el.createConvBtnLabel.textContent = "Tạo yêu cầu hỗ trợ";
    } else if (agent) {
      el.queueTitle.textContent = "Hàng Đợi Hỗ Trợ";
      el.queueSubtitle.textContent = "GET /conversations";
      el.createConvForm.classList.add("hidden");
    } else {
      el.queueTitle.textContent = sandbox ? "Hàng Đợi Demo" : "Tất Cả Hội Thoại";
      el.queueSubtitle.textContent = "GET /conversations";
      el.createConvForm.classList.toggle("hidden", !sandbox);
      el.sandboxCustIdentityRow.classList.toggle("hidden", !sandbox);
      el.createConvBtnLabel.textContent = "Tạo phiên thử nghiệm";
    }

    // Customer & Agent Cards visibility
    el.cardCustomer.classList.toggle("hidden", !(cust || sandbox));
    el.cardAgent.classList.toggle("hidden", cust);

    el.custPaneTitle.textContent = sandbox ? "Khung Khách Hàng (Demo)" : "Hỗ Trợ Trực Tuyến";
    el.agentPaneTitle.textContent = sandbox ? "Khung Tư Vấn Viên (Demo)" : (admin ? "Giám Sát & Phản Hồi Quản Trị" : "Không Gian Tư Vấn Viên");

    // Sandbox agent inputs vs auto-authenticated agent
    el.sandboxAgentInputs.classList.toggle("hidden", !sandbox);

    // Telemetry visibility
    el.toggleTelemetryBtn.classList.toggle("hidden", !agent);
    if (admin) {
      el.telemetryCard.classList.remove("hidden");
    } else if (agent) {
      el.telemetryCard.classList.toggle("hidden", !state.agentTelemetryOpen);
    } else {
      el.telemetryCard.classList.add("hidden");
    }
  }

  function buildFilterTabs() {
    el.filterBar.innerHTML = "";
    const tabs = isAgentRole()
      ? [
          { value: "", label: "Tất cả" },
          { value: "Waiting", label: "Đang chờ" },
          { value: "MyActive", label: "Đang phụ trách" },
          { value: "Closed", label: "Đã đóng" }
        ]
      : [
          { value: "", label: "Tất cả" },
          { value: "Waiting", label: "Chờ tiếp nhận" },
          { value: "Active", label: "Đang hỗ trợ" },
          { value: "Closed", label: "Đã đóng" }
        ];

    tabs.forEach((t) => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "filter-pill" + (state.statusFilter === t.value ? " active" : "");
      btn.setAttribute("data-status", t.value);
      btn.textContent = t.label;
      btn.addEventListener("click", () => {
        state.statusFilter = t.value;
        el.filterBar.querySelectorAll(".filter-pill").forEach((b) => b.classList.toggle("active", b === btn));
        loadConversations({ autoSelect: false });
      });
      el.filterBar.appendChild(btn);
    });
  }

  async function setAdminMode(mode) {
    if (!isAdminRole() || state.adminMode === mode) return;
    state.adminMode = mode;
    applyRoleLayout();
    if (mode === "sandbox" && !isHubConnected(state.customerHub)) {
      await ensureCustomerHubStarted();
      if (state.selectedConvId) {
        await joinHubGroups(state.selectedConvId);
        // Re-sync messages to customer pane
        await selectConversation(state.selectedConvId);
      }
    } else {
      syncSelectedUi();
    }
    updateHubBadges();
  }

  /* ------------------------------------------------------------------------
     Admin Company Overview (GET /stats/overview & GET /auth/agents)
     ------------------------------------------------------------------------ */
  async function loadAdminOverview() {
    if (!isAdminRole()) return;
    try {
      const [statsRes, agentsRes] = await Promise.all([
        apiFetch("/stats/overview"),
        apiFetch("/auth/agents")
      ]);

      if (statsRes.ok) {
        const s = await statsRes.json();
        el.ovWaiting.textContent = String(s.waitingCount ?? 0);
        el.ovActive.textContent = String(s.activeCount ?? 0);
        el.ovClosed.textContent = String(s.closedCount ?? 0);
        el.ovMessages.textContent = String(s.totalMessages ?? 0);
        el.ovAvgResponse.textContent = s.averageFirstResponseSeconds !== null && s.averageFirstResponseSeconds !== undefined
          ? `${Number(s.averageFirstResponseSeconds).toFixed(2)}s`
          : "--";
        el.ovAvgRating.innerHTML = s.averageRating !== null && s.averageRating !== undefined
          ? `${Number(s.averageRating).toFixed(2)} ${starSvg(14, true)}`
          : "--";
        el.ovOnlineAgentsLabel.textContent = `Kết nối Hub trực tuyến: ${s.onlineAgents ?? 0}`;
      }

      if (agentsRes.ok) {
        const agents = await agentsRes.json();
        state.agents = Array.isArray(agents) ? agents : [];
        renderAgentsStrip(state.agents);
        populateTransferAgents();
      }
    } catch (err) {
      showToast("Lỗi tải tổng quan", err.message, "error");
    }
  }

  async function loadAgentsDirectory() {
    if (isCustomerRole()) return;
    try {
      const res = await apiFetch("/auth/agents");
      if (!res.ok) return;
      const agents = await res.json();
      state.agents = Array.isArray(agents) ? agents : [];
      if (isAdminRole()) {
        renderAgentsStrip(state.agents);
      }
      populateTransferAgents();
    } catch (_) {}
  }

  function populateTransferAgents() {
    const select = el.transferAgentSelect;
    if (!select) return;
    const prevValue = select.value;
    select.innerHTML = `<option value="">Chọn tư vấn viên nhận phiên...</option>`;
    const currentAgentId = state.selectedConversation && state.selectedConversation.agentId
      ? String(state.selectedConversation.agentId).toLowerCase()
      : "";

    state.agents.forEach((a) => {
      const val = a.email || a.id;
      const opt = document.createElement("option");
      opt.value = val;
      opt.setAttribute("data-agent-name", a.fullName || val);
      const isCurrent = currentAgentId && (String(a.email || "").toLowerCase() === currentAgentId || String(a.id || "").toLowerCase() === currentAgentId);
      const dept = a.department ? ` — ${a.department}` : "";
      opt.textContent = `${a.fullName}${dept}${isCurrent ? " (hiện tại)" : ""}`;
      select.appendChild(opt);
    });

    if (prevValue && Array.from(select.options).some((o) => o.value === prevValue)) {
      select.value = prevValue;
    }
    updateTransferButtonState();
  }

  function updateTransferButtonState() {
    const conv = state.selectedConversation;
    const isActive = Boolean(state.selectedConvId && conv && conv.status === "Active");
    el.transferConvBtn.disabled = !isActive || !el.transferAgentSelect.value;
  }

  function showAddAgentError(msg) {
    if (!msg) {
      el.addAgentError.classList.add("hidden");
      el.addAgentErrorText.textContent = "";
      return;
    }
    el.addAgentErrorText.textContent = msg;
    el.addAgentError.classList.remove("hidden");
  }

  function toggleAddAgentPanel(open) {
    if (!isAdminRole()) {
      el.addAgentPanel.classList.add("hidden");
      return;
    }
    showAddAgentError("");
    el.addAgentPanel.classList.toggle("hidden", !open);
    if (open) {
      el.newAgentFullName.focus();
    }
  }

  async function handleAddAgent(event) {
    event.preventDefault();
    if (!isAdminRole()) return;
    showAddAgentError("");

    const fullName = el.newAgentFullName.value.trim();
    const email = el.newAgentEmail.value.trim();
    const password = el.newAgentPassword.value;
    const department = el.newAgentDepartment.value.trim() || null;

    if (!fullName || !email || password.length < 6) {
      showAddAgentError("Vui lòng nhập họ tên, email hợp lệ và mật khẩu tối thiểu 6 ký tự.");
      return;
    }

    el.addAgentSubmitBtn.disabled = true;
    try {
      const res = await apiFetch("/admin/agents", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ email, fullName, password, department })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        const msg = data.message || `Tạo nhân viên thất bại (HTTP ${res.status}).`;
        showAddAgentError(msg);
        showToast("Tạo nhân viên thất bại", msg, "error");
        return;
      }
      el.addAgentForm.reset();
      toggleAddAgentPanel(false);
      showToast("Đã tạo nhân viên mới", `${data.fullName} (${data.email}) đã được thêm vào đội ngũ hỗ trợ.`, "success");
      await loadAdminOverview();
    } catch (err) {
      showAddAgentError(err.message || "Lỗi kết nối khi tạo nhân viên.");
      showToast("Lỗi mạng", err.message, "error");
    } finally {
      el.addAgentSubmitBtn.disabled = false;
    }
  }

  function renderAgentsStrip(agents) {
    el.agentsStrip.innerHTML = "";
    if (agents.length === 0) {
      el.agentsStrip.innerHTML = `<span class="agent-chip-dept mono">Chưa có nhân viên nào.</span>`;
      return;
    }
    agents.forEach((a) => {
      const chip = document.createElement("div");
      chip.className = "agent-chip";
      const roleClass = String(a.role || "Agent").toLowerCase();
      chip.innerHTML = `
        <span class="user-avatar" aria-hidden="true">${escapeHtml(getInitials(a.fullName))}</span>
        <div>
          <div class="agent-chip-name">${escapeHtml(a.fullName)}</div>
          <div class="agent-chip-dept">${escapeHtml(a.department || a.email)}</div>
        </div>
        <span class="role-badge role-${roleClass} mono">${escapeHtml(roleLabelVi(a.role))}</span>
        <span class="agent-chip-load" title="Số phiên đang phụ trách">${a.activeConversationCount} phiên</span>
      `;
      el.agentsStrip.appendChild(chip);
    });
  }

  /* ------------------------------------------------------------------------
     SignalR Hubs (Authenticated via accessTokenFactory)
     ------------------------------------------------------------------------ */
  function isHubConnected(hub) {
    return Boolean(hub && typeof window.signalR !== "undefined" && hub.state === window.signalR.HubConnectionState.Connected);
  }

  function hubStateText(hub) {
    if (!hub || typeof window.signalR === "undefined") return "disconnected";
    switch (hub.state) {
      case window.signalR.HubConnectionState.Connected: return "connected";
      case window.signalR.HubConnectionState.Reconnecting:
      case window.signalR.HubConnectionState.Connecting: return "reconnecting";
      default: return "disconnected";
    }
  }

  function setBadge(target, stateStr) {
    const labelMap = {
      connected: "đã kết nối",
      reconnecting: "đang kết nối lại",
      disconnected: "ngắt kết nối"
    };
    target.textContent = labelMap[stateStr] || stateStr;
    target.className = `conn-badge ${stateStr} mono`;
  }

  function updateHubBadges() {
    const needCust = isCustomerRole() || isSandboxMode();
    const needAgent = !isCustomerRole();

    const cState = hubStateText(state.customerHub);
    const aState = hubStateText(state.agentHub);

    setBadge(el.custHubState, cState);
    setBadge(el.agentHubState, aState);

    const activeStates = [];
    if (needCust) activeStates.push(cState);
    if (needAgent) activeStates.push(aState);

    if (activeStates.length > 0 && activeStates.every((s) => s === "connected")) {
      el.globalHubDot.className = "pulse-dot";
      el.globalHubText.textContent = "Đã kết nối Hub (/hubs/chat)";
    } else if (activeStates.some((s) => s === "reconnecting")) {
      el.globalHubDot.className = "pulse-dot connecting";
      el.globalHubText.textContent = "Đang kết nối lại /hubs/chat";
    } else {
      el.globalHubDot.className = "pulse-dot disconnected";
      el.globalHubText.textContent = "Mất kết nối Hub";
    }
  }

  function buildHubConnection() {
    return new window.signalR.HubConnectionBuilder()
      .withUrl("/hubs/chat", {
        accessTokenFactory: () => state.token || ""
      })
      .withAutomaticReconnect()
      .build();
  }

  async function ensureCustomerHubStarted() {
    if (typeof window.signalR === "undefined") return;
    if (state.customerHub && isHubConnected(state.customerHub)) return;

    state.customerHub = buildHubConnection();
    wireHubLifecycle(state.customerHub);

    state.customerHub.on("ReceiveMessage", (m) => {
      if (m.conversationId === state.selectedConvId) {
        appendMessage(el.custMessages, m, "Realtime");
        if (m.senderRole === "Agent") hideTypingIndicator("custPane");
        scheduleTelemetryRefresh();
      }
    });

    state.customerHub.on("Typing", (evt) => {
      if (!evt || evt.conversationId !== state.selectedConvId) return;
      if (evt.role === "Agent") {
        showTypingIndicator("custPane", `${evt.participantName || "Agent"} đang nhập...`, evt.isTyping);
      }
    });

    state.customerHub.on("AgentJoined", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        appendSystem(el.custMessages, `Tư vấn viên ${conv.agentName || conv.agentId} đã tham gia (${conv.status})`);
        syncSelectedUi();
        scheduleTelemetryRefresh();
      }
      loadConversations({ autoSelect: false });
    });

    state.customerHub.on("ConversationClosed", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        hideAllTypingIndicators();
        appendSystem(el.custMessages, "Phiên hỗ trợ đã đóng");
        syncSelectedUi();
        scheduleTelemetryRefresh();
      }
      loadConversations({ autoSelect: false });
    });

    state.customerHub.on("ConversationUpdated", (conv) => {
      if (conv && conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        syncSelectedUi();
      }
      loadConversations({ autoSelect: false });
    });

    state.customerHub.on("Error", (err) => {
      showToast(`Customer Hub Error (${err.code || "ERR"})`, err.message || "Operation failed.", "error");
    });

    try {
      await state.customerHub.start();
    } catch (err) {
      showToast("SignalR Error", err.message || "Could not connect Customer hub.", "error");
    }
  }

  async function ensureAgentHubStarted() {
    if (typeof window.signalR === "undefined") return;
    if (state.agentHub && isHubConnected(state.agentHub)) return;

    state.agentHub = buildHubConnection();
    wireHubLifecycle(state.agentHub);

    state.agentHub.on("ReceiveMessage", (m) => {
      if (m.conversationId === state.selectedConvId) {
        appendMessage(el.agentMessages, m, "Realtime");
        if (m.senderRole === "Customer") hideTypingIndicator("agentPane");
        scheduleTelemetryRefresh();
      }
    });

    state.agentHub.on("Typing", (evt) => {
      if (!evt || evt.conversationId !== state.selectedConvId) return;
      if (evt.role === "Customer") {
        showTypingIndicator("agentPane", `${evt.participantName || "Customer"} đang nhập...`, evt.isTyping);
      }
    });

    state.agentHub.on("AgentJoined", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        appendSystem(el.agentMessages, `Đã tiếp nhận bởi ${conv.agentName || conv.agentId} (${conv.status})`);
        syncSelectedUi();
        scheduleTelemetryRefresh();
        showToast("Đã tiếp nhận phiên", `${conv.agentName || conv.agentId} đang hỗ trợ phiên này.`, "success");
      }
      loadConversations({ autoSelect: false });
      if (isAdminRole()) loadAdminOverview();
    });

    state.agentHub.on("ConversationClosed", (conv) => {
      if (conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        hideAllTypingIndicators();
        appendSystem(el.agentMessages, "Phiên hỗ trợ đã đóng");
        syncSelectedUi();
        scheduleTelemetryRefresh();
        showToast("Đã đóng phiên", `Ticket ${shortId(conv.id)} đã chuyển sang Closed.`, "info");
      }
      loadConversations({ autoSelect: false });
      if (isAdminRole()) loadAdminOverview();
    });

    state.agentHub.on("ConversationUpdated", (conv) => {
      if (conv && conv.id === state.selectedConvId) {
        state.selectedConversation = conv;
        syncSelectedUi();
      }
      loadConversations({ autoSelect: false });
      if (isAdminRole()) loadAdminOverview();
    });

    state.agentHub.on("Error", (err) => {
      showToast(`Agent Hub Error (${err.code || "ERR"})`, err.message || "Operation failed.", "error");
    });

    try {
      await state.agentHub.start();
    } catch (err) {
      showToast("SignalR Error", err.message || "Could not connect Agent hub.", "error");
    }
  }

  function wireHubLifecycle(hub) {
    hub.onreconnecting(updateHubBadges);
    hub.onreconnected(async () => {
      updateHubBadges();
      if (state.selectedConvId) {
        await joinHubGroups(state.selectedConvId);
      }
    });
    hub.onclose(updateHubBadges);
  }

  async function initHubs() {
    await stopHubs();
    if (typeof window.signalR === "undefined") {
      updateHubBadges();
      showToast("SignalR Unavailable", "Could not load SignalR client library from CDN.", "error");
      return;
    }

    const tasks = [];
    if (isCustomerRole() || isSandboxMode()) {
      tasks.push(ensureCustomerHubStarted());
    }
    if (!isCustomerRole()) {
      tasks.push(ensureAgentHubStarted());
    }
    await Promise.all(tasks);
    updateHubBadges();
  }

  async function stopHubs() {
    const tasks = [];
    if (state.customerHub) {
      tasks.push(state.customerHub.stop().catch(() => {}));
      state.customerHub = null;
    }
    if (state.agentHub) {
      tasks.push(state.agentHub.stop().catch(() => {}));
      state.agentHub = null;
    }
    if (tasks.length > 0) await Promise.allSettled(tasks);
    updateHubBadges();
  }

  function getActiveCustomerIdentity() {
    if (isCustomerRole() && state.user) {
      return { id: state.user.email, name: state.user.fullName };
    }
    const conv = state.selectedConversation;
    return {
      id: (conv && conv.customerId) || el.custId.value.trim() || "CUS01",
      name: (conv && conv.customerName) || el.custName.value.trim() || "Customer"
    };
  }

  function getActiveAgentIdentity() {
    if (!isSandboxMode() && state.user) {
      return { id: state.user.email, name: state.user.fullName };
    }
    return {
      id: el.agentId.value.trim() || (state.user && state.user.email) || "AGT01",
      name: el.agentName.value.trim() || (state.user && state.user.fullName) || "Agent"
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
      await Promise.allSettled(tasks);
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
     Typing Indicators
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
      state.typingTimers[role] = setTimeout(() => notifyTyping(role, false), 1600);
    } else {
      clearTimeout(state.typingTimers[role]);
      if (state.isTypingSent[role]) {
        state.isTypingSent[role] = false;
        hub.invoke("SendTyping", state.selectedConvId, identity.id, identity.name, role, false).catch(() => {});
      }
    }
  }

  /* ------------------------------------------------------------------------
     Conversations REST & Selection
     ------------------------------------------------------------------------ */
  async function loadConversations(options) {
    if (!state.user) return;
    const autoSelect = !(options && options.autoSelect === false);

    const params = new URLSearchParams();
    if (isCustomerRole()) {
      params.set("mine", "true");
    }
    if (state.statusFilter === "MyActive") {
      params.set("status", "Active");
    } else if (state.statusFilter) {
      params.set("status", state.statusFilter);
    }
    if (state.searchQuery) {
      params.set("q", state.searchQuery);
    }
    if (state.categoryFilter) {
      params.set("category", state.categoryFilter);
    }
    if (state.priorityFilter) {
      params.set("priority", state.priorityFilter);
    }

    const qs = params.toString();
    const url = qs ? `/conversations?${qs}` : "/conversations";

    try {
      const res = await apiFetch(url);
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      let list = await res.json();
      list = Array.isArray(list) ? list : [];

      if (state.statusFilter === "MyActive" && state.user) {
        const uid = String(state.user.id || "").toLowerCase();
        const uemail = String(state.user.email || "").toLowerCase();
        list = list.filter((c) => {
          const aid = String(c.agentId || "").toLowerCase();
          return aid === uid || aid === uemail || c.agentName === state.user.fullName;
        });
      }

      state.conversations = list;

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
      showToast("Failed to Load Tickets", err.message, "error");
    }
  }

  function renderConversationList() {
    el.convCountChip.textContent = String(state.conversations.length);
    el.convList.innerHTML = "";

    if (state.conversations.length === 0) {
      const label = state.statusFilter ? ` (${escapeHtml(state.statusFilter)})` : "";
      el.convList.innerHTML = `<div class="conv-empty">Chưa có yêu cầu hỗ trợ nào${label}.</div>`;
      return;
    }

    state.conversations.forEach((c, idx) => {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "conv-item" + (c.id === state.selectedConvId ? " selected" : "");
      item.style.setProperty("--stagger-idx", String(Math.min(idx, 10)));
      item.addEventListener("click", () => selectConversation(c.id));

      const agentMeta = c.agentName ? `<span>TVV: ${escapeHtml(c.agentName)}</span>` : `<span>chưa nhận</span>`;
      const subjectText = c.subject ? escapeHtml(c.subject) : "Không có tiêu đề";
      const category = c.category === "General" ? "Chung" : (c.category || "Chung");
      const priority = c.priority || "Normal";
      const ratingBadge = c.rating
        ? `<span class="csat-mini-badge">${c.rating} ${starSvg(10, true)}</span>`
        : "";

      item.innerHTML = `
        <div class="conv-top">
          <span class="conv-name">${escapeHtml(c.customerName)}</span>
          <span class="status-pill ${escapeHtml(c.status)}">${escapeHtml(statusLabelVi(c.status))}</span>
        </div>
        <div class="conv-subject">${subjectText}</div>
        <div class="ticket-badges">
          <span class="meta-chip">${escapeHtml(category)}</span>
          <span class="priority-pill ${escapeHtml(priority)}">${escapeHtml(priorityLabelVi(priority))}</span>
          ${ratingBadge}
        </div>
        <div class="conv-meta">
          <span>${shortId(c.id)}</span>
          <span>tin: ${c.messageCount}</span>
          ${agentMeta}
        </div>
      `;
      el.convList.appendChild(item);
    });
  }

  async function createConversation(event) {
    event.preventDefault();
    const subject = el.subject.value.trim();
    const category = el.ticketCategory.value || "Khác";
    const priority = el.ticketPriority.value || "Normal";

    let customerId = state.user ? state.user.email : "";
    let customerName = state.user ? state.user.fullName : "";

    if (isSandboxMode()) {
      customerId = el.custId.value.trim() || customerId;
      customerName = el.custName.value.trim() || customerName;
    }

    if (!customerId || !customerName) {
      showToast("Missing Fields", "Customer ID and Customer Name are required.", "error");
      return;
    }

    el.createConvBtn.disabled = true;
    try {
      const res = await apiFetch("/conversations", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ customerId, customerName, subject, category, priority })
      });
      const payload = await res.json();
      if (!res.ok) {
        showToast(`Create Failed (${payload.code || res.status})`, payload.message || "Request rejected.", "error");
        return;
      }
      el.subject.value = "";
      showToast("Đã tạo yêu cầu", `Ticket ${shortId(payload.id)} đã vào hàng đợi Waiting.`, "success");
      await loadConversations({ autoSelect: false });
      await selectConversation(payload.id);
      if (isAdminRole()) await loadAdminOverview();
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
    state.csatRating = 0;
    hideAllTypingIndicators();

    try {
      if (previousId && previousId !== id) {
        await leaveHubGroups(previousId);
        if (version !== state.selectionVersion) return;
      }

      const [detailRes, msgRes] = await Promise.all([
        apiFetch(`/conversations/${id}`),
        apiFetch(`/conversations/${id}/messages`)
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
          appendSystem(el.custMessages, `Đã kết nối phòng ${groupName(id)}`);
          appendSystem(el.agentMessages, `Đã kết nối phòng ${groupName(id)}`);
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

      if (isAdminRole() || (isAgentRole() && state.agentTelemetryOpen)) {
        await loadTelemetry();
      }
      if (!isCustomerRole()) {
        await loadConversationNotes(id);
      }
    } catch (err) {
      if (version === state.selectionVersion) {
        showToast("Failed to Open Session", err.message, "error");
      }
    }
  }

  /* ------------------------------------------------------------------------
     Agent Actions (Claim/Join, Send, Close) & CSAT Rating
     ------------------------------------------------------------------------ */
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

    const agent = getActiveAgentIdentity();
    try {
      notifyTyping("Customer", false);
      notifyTyping("Agent", false);
      await state.agentHub.invoke("CloseConversation", state.selectedConvId, agent.id);
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Close Failed", err.message, "error");
    }
  }

  async function reopenConversation() {
    if (!state.selectedConvId || isCustomerRole()) return;
    const id = state.selectedConvId;
    const agent = getActiveAgentIdentity();
    el.reopenConvBtn.disabled = true;
    try {
      const res = await apiFetch(`/conversations/${id}/reopen`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ reopenedBy: agent.id })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        showToast("Reopen Failed", data.message || `HTTP ${res.status}`, "error");
        syncSelectedUi();
        return;
      }
      state.selectedConversation = data;
      appendSystem(el.agentMessages, `Phiên đã được mở lại bởi ${agent.name} (${statusLabelVi(data.status)})`);
      if (isSandboxMode()) {
        appendSystem(el.custMessages, `Phiên hỗ trợ đã được mở lại (${statusLabelVi(data.status)})`);
      }
      syncSelectedUi();
      showToast("Đã mở lại phiên", `Yêu cầu ${shortId(id)} đã chuyển về Đang hỗ trợ.`, "success");
      await loadConversations({ autoSelect: false });
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Lỗi mở lại phiên", err.message, "error");
      syncSelectedUi();
    }
  }

  async function transferConversation() {
    if (!state.selectedConvId || isCustomerRole()) return;
    const targetAgentId = el.transferAgentSelect.value;
    if (!targetAgentId) return;
    const selectedOpt = el.transferAgentSelect.options[el.transferAgentSelect.selectedIndex];
    const targetAgentName = (selectedOpt && selectedOpt.getAttribute("data-agent-name")) || targetAgentId;
    const agent = getActiveAgentIdentity();
    const id = state.selectedConvId;

    el.transferConvBtn.disabled = true;
    try {
      const res = await apiFetch(`/conversations/${id}/transfer`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          targetAgentId,
          targetAgentName,
          transferredBy: agent.id
        })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        showToast("Transfer Failed", data.message || `HTTP ${res.status}`, "error");
        updateTransferButtonState();
        return;
      }
      state.selectedConversation = data;
      syncSelectedUi();
      showToast("Đã chuyển phiên", `Đã chuyển cho ${data.agentName || targetAgentName}.`, "success");
      await loadConversations({ autoSelect: false });
      scheduleTelemetryRefresh();
    } catch (err) {
      showToast("Lỗi chuyển phiên", err.message, "error");
      updateTransferButtonState();
    }
  }

  async function exportTranscript(format) {
    if (!state.selectedConvId || isCustomerRole()) return;
    const id = state.selectedConvId;
    const btn = format === "json" ? el.exportJsonBtn : el.exportTxtBtn;
    btn.disabled = true;
    try {
      const res = await apiFetch(`/conversations/${id}/export?format=${encodeURIComponent(format)}`);
      if (!res.ok) {
        const errData = await res.json().catch(() => ({}));
        showToast("Export Failed", errData.message || `HTTP ${res.status}`, "error");
        return;
      }
      const blob = await res.blob();
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      a.download = `conversation-${String(id).replace(/-/g, "")}.${format}`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
      showToast("Đã xuất biên bản", `Đã tải tệp ${a.download}`, "success");
    } catch (err) {
      showToast("Lỗi xuất biên bản", err.message, "error");
    } finally {
      syncSelectedUi();
    }
  }

  /* ------------------------------------------------------------------------
     Internal Team Notes (Agent & Admin ONLY — hidden from Customer)
     ------------------------------------------------------------------------ */
  async function loadConversationNotes(convId) {
    if (isCustomerRole() || !convId) {
      state.notes = [];
      renderNotesList();
      return;
    }
    try {
      const res = await apiFetch(`/conversations/${convId}/notes`);
      if (state.selectedConvId !== convId) return;
      if (!res.ok) {
        state.notes = [];
        renderNotesList();
        return;
      }
      const list = await res.json();
      if (state.selectedConvId !== convId) return;
      state.notes = Array.isArray(list) ? list : [];
      renderNotesList();
    } catch (_) {
      if (state.selectedConvId === convId) {
        state.notes = [];
        renderNotesList();
      }
    }
  }

  function renderNotesList() {
    el.notesCountBadge.textContent = String(state.notes.length);
    el.notesList.innerHTML = "";

    if (!state.selectedConvId) {
      el.notesList.innerHTML = `<div class="notes-empty mono">Chọn một phiên hỗ trợ để xem hoặc thêm ghi chú nội bộ.</div>`;
      return;
    }

    if (state.notes.length === 0) {
      el.notesList.innerHTML = `<div class="notes-empty mono">Chưa có ghi chú nội bộ nào. Ghi chú chỉ hiển thị với Tư vấn viên và Quản trị viên.</div>`;
      return;
    }

    state.notes.forEach((n) => {
      const item = document.createElement("div");
      item.className = "note-item";
      const roleLower = String(n.authorRole || "Agent").toLowerCase();
      const time = n.createdAt ? new Date(n.createdAt).toLocaleString() : "";
      item.innerHTML = `
        <div class="note-item-head">
          <span class="note-author-group">
            <span class="note-author">${escapeHtml(n.authorName || n.authorId || "Team")}</span>
            <span class="role-badge role-${roleLower} mono">${escapeHtml(n.authorRole || "AGENT")}</span>
          </span>
          <span class="note-time mono">${escapeHtml(time)}</span>
        </div>
        <div class="note-content">${escapeHtml(n.content)}</div>
      `;
      el.notesList.appendChild(item);
    });
    el.notesList.scrollTop = el.notesList.scrollHeight;
  }

  async function submitConversationNote(event) {
    event.preventDefault();
    if (isCustomerRole() || !state.selectedConvId) return;
    const content = el.noteInput.value.trim();
    if (!content) return;

    const id = state.selectedConvId;
    el.noteSubmitBtn.disabled = true;
    try {
      const res = await apiFetch(`/conversations/${id}/notes`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ content })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        showToast("Note Failed", data.message || `HTTP ${res.status}`, "error");
        return;
      }
      el.noteInput.value = "";
      state.notes.push(data);
      renderNotesList();
      showToast("Đã lưu ghi chú", "Đã thêm vào ghi chú nội bộ của đội ngũ.", "success");
    } catch (err) {
      showToast("Lỗi lưu ghi chú", err.message, "error");
    } finally {
      el.noteSubmitBtn.disabled = !state.selectedConvId;
    }
  }

  function updateCsatStarsVisual(hoverValue = 0) {
    const activeVal = hoverValue || state.csatRating;
    el.csatStarBtns.forEach((btn) => {
      const val = Number(btn.getAttribute("data-star"));
      btn.classList.toggle("active", val <= state.csatRating);
      btn.classList.toggle("hovered", hoverValue > 0 && val <= activeVal);
    });
    el.csatSubmitBtn.disabled = state.csatRating < 1 || state.csatRating > 5;
  }

  async function submitCsatRating() {
    if (!state.selectedConvId || state.csatRating < 1 || state.csatRating > 5) return;
    el.csatSubmitBtn.disabled = true;
    try {
      const comment = el.csatComment.value.trim() || null;
      const res = await apiFetch(`/conversations/${state.selectedConvId}/rate`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ rating: state.csatRating, comment })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        showToast("Gửi đánh giá thất bại", data.message || `HTTP ${res.status}`, "error");
        el.csatSubmitBtn.disabled = false;
        return;
      }
      state.selectedConversation = data;
      el.csatComment.value = "";
      syncSelectedUi();
      showToast("Cảm ơn đánh giá!", `Bạn đã đánh giá ${data.rating}/5 sao cho phiên hỗ trợ.`, "success");
      await loadConversations({ autoSelect: false });
      if (isAdminRole()) await loadAdminOverview();
    } catch (err) {
      showToast("Network Error", err.message, "error");
      el.csatSubmitBtn.disabled = false;
    }
  }

  /* ------------------------------------------------------------------------
     Telemetry & Persisted Reconciliation
     ------------------------------------------------------------------------ */
  function scheduleTelemetryRefresh() {
    if (state.telemetryTimer) clearTimeout(state.telemetryTimer);
    state.telemetryTimer = setTimeout(async () => {
      const jobs = [loadConversations({ autoSelect: false }), reconcilePersistedMessages()];
      if (isAdminRole() || (isAgentRole() && state.agentTelemetryOpen)) {
        jobs.push(loadTelemetry());
      }
      if (isAdminRole()) {
        jobs.push(loadAdminOverview());
      }
      await Promise.all(jobs);
    }, 550);
  }

  async function reconcilePersistedMessages() {
    const id = state.selectedConvId;
    if (!id) return;
    try {
      const res = await apiFetch(`/conversations/${id}/messages`);
      if (!res.ok || state.selectedConvId !== id) return;
      const persisted = await res.json();
      if (!Array.isArray(persisted) || state.selectedConvId !== id) return;
      for (const m of persisted) {
        markMessagePersisted(el.custMessages, m.id);
        markMessagePersisted(el.agentMessages, m.id);
      }
    } catch (_) {}
  }

  async function loadTelemetry() {
    if (!state.selectedConvId) return;
    const id = state.selectedConvId;
    el.telemetrySyncLabel.textContent = "đang đồng bộ...";

    try {
      const [summaryRes, eventsRes] = await Promise.all([
        apiFetch(`/conversations/${id}/summary`),
        apiFetch(`/conversations/${id}/events`)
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

      el.telemetrySyncLabel.textContent = `đồng bộ lúc ${new Date().toLocaleTimeString()}`;
    } catch (err) {
      if (state.selectedConvId === id) {
        el.telemetrySyncLabel.textContent = "lỗi đồng bộ";
        showToast("Lỗi đồng bộ dữ liệu", err.message, "error");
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
      targetEl.textContent = format(startVal + delta * eased);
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
    el.eventCountLabel.textContent = `${events.length} sự kiện`;
    el.auditStream.innerHTML = "";

    if (events.length === 0) {
      el.auditStream.innerHTML = `<div class="audit-empty mono">Chưa có sự kiện nào được lưu cho phiên này.</div>`;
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
    if (t.includes("transferred")) return "ev-transferred";
    if (t.includes("reopened")) return "ev-reopened";
    if (t.includes("closed")) return "ev-closed";
    return "ev-message";
  }

  /* ------------------------------------------------------------------------
     UI State Sync Helpers
     ------------------------------------------------------------------------ */
  function syncSelectedUi() {
    const conv = state.selectedConversation;
    const hasSelection = Boolean(state.selectedConvId && conv);
    const isClosed = hasSelection && conv.status === "Closed";
    const isWaiting = hasSelection && conv.status === "Waiting";

    const grp = hasSelection ? groupName(conv.id) : "nhóm: chưa chọn";
    el.custGroupTag.textContent = grp;
    el.agentGroupTag.textContent = grp;

    el.telemetryIdLabel.textContent = hasSelection ? shortId(conv.id) : "{id}";
    el.telemetryIdLabel2.textContent = hasSelection ? shortId(conv.id) : "{id}";
    el.refreshTelemetryBtn.disabled = !hasSelection;

    if (hasSelection) {
      const category = conv.category === "General" ? "Chung" : (conv.category || "Chung");
      const priority = conv.priority || "Normal";
      const subjectLabel = conv.subject ? ` — ${conv.subject}` : "";

      // Customer Strip
      el.custSessionText.textContent = `${conv.customerName} (${conv.customerId})${subjectLabel}`;
      el.custTicketBadges.classList.remove("hidden");
      el.custCatChip.textContent = category;
      el.custPriChip.textContent = priorityLabelVi(priority);
      el.custPriChip.className = `priority-pill ${priority}`;
      el.copyConvIdText.textContent = shortId(conv.id);
      el.copyConvIdBtn.classList.remove("hidden");
      el.custStatusPill.textContent = statusLabelVi(conv.status);
      el.custStatusPill.className = `status-pill ${conv.status}`;

      // Agent Metadata Bar
      el.agentMetaCustomer.textContent = `${conv.customerName} (${conv.customerId})`;
      el.agentMetaSubject.textContent = conv.subject || "Không có tiêu đề";
      el.agentMetaCat.textContent = category;
      el.agentMetaCat.classList.remove("hidden");
      el.agentMetaPri.textContent = priorityLabelVi(priority);
      el.agentMetaPri.className = `priority-pill ${priority}`;
      el.agentCopyConvIdText.textContent = shortId(conv.id);
      el.agentCopyConvIdBtn.classList.remove("hidden");
      el.agentStatusPill.textContent = statusLabelVi(conv.status);
      el.agentStatusPill.className = `status-pill ${conv.status}`;

      if (conv.rating) {
        el.agentMetaRating.innerHTML = `CSAT ${conv.rating}/5 ${starSvg(11, true)}`;
        el.agentMetaRating.title = conv.ratingComment || "";
        el.agentMetaRating.classList.remove("hidden");
      } else {
        el.agentMetaRating.classList.add("hidden");
      }
    } else {
      el.custSessionText.textContent = "Chọn hoặc tạo một yêu cầu hỗ trợ để kết nối.";
      el.custTicketBadges.classList.add("hidden");
      el.copyConvIdBtn.classList.add("hidden");
      el.custStatusPill.className = "status-pill hidden";

      el.agentMetaCustomer.textContent = "Chưa chọn yêu cầu";
      el.agentMetaSubject.textContent = "Chọn một phiên từ hàng đợi bên trái để tiếp nhận và phản hồi.";
      el.agentMetaCat.classList.add("hidden");
      el.agentMetaPri.classList.add("hidden");
      el.agentMetaRating.classList.add("hidden");
      el.agentCopyConvIdBtn.classList.add("hidden");
      el.agentStatusPill.className = "status-pill hidden";
    }

    // Closed banners
    el.custClosedBanner.classList.toggle("hidden", !isClosed);
    el.agentClosedBanner.classList.toggle("hidden", !isClosed);

    // CSAT Rating Card (shown in Customer pane when closed)
    const showCsat = isClosed && (isCustomerRole() || isSandboxMode());
    el.csatCard.classList.toggle("hidden", !showCsat);
    if (showCsat) {
      if (conv.rating) {
        el.csatStatusLabel.textContent = `Đã đánh giá ${conv.rating}/5`;
        el.csatFormWrap.classList.add("hidden");
        el.csatSubmittedView.classList.remove("hidden");
        let starsHtml = "";
        for (let i = 1; i <= 5; i++) {
          starsHtml += starSvg(18, i <= conv.rating);
        }
        el.csatReadonlyStars.innerHTML = starsHtml;
        el.csatReadonlyComment.textContent = conv.ratingComment
          ? `"${conv.ratingComment}"`
          : "Cảm ơn bạn đã gửi đánh giá chất lượng phục vụ.";
      } else {
        el.csatStatusLabel.textContent = "Chưa đánh giá";
        el.csatFormWrap.classList.remove("hidden");
        el.csatSubmittedView.classList.add("hidden");
        updateCsatStarsVisual(0);
      }
    }

    // Composers & Controls
    const isActive = hasSelection && conv.status === "Active";
    const canSend = hasSelection && !isClosed;
    el.custInput.disabled = !canSend;
    el.custSendBtn.disabled = !canSend;
    el.agentInput.disabled = !canSend;
    el.agentSendBtn.disabled = !canSend;
    el.agentJoinBtn.disabled = !hasSelection || !isWaiting;
    el.closeConvBtn.disabled = !canSend;
    el.quickChips.forEach((chip) => { chip.disabled = !canSend; });

    // Full-Edition Agent/Admin Actions: Reopen, Export, Transfer, Notes
    el.reopenConvBtn.classList.toggle("hidden", !isClosed);
    el.reopenConvBtn.disabled = !isClosed;
    el.exportTxtBtn.disabled = !hasSelection;
    el.exportJsonBtn.disabled = !hasSelection;
    el.transferControlsWrap.classList.toggle("hidden", !isActive);
    if (isActive) {
      populateTransferAgents();
    } else {
      el.transferConvBtn.disabled = true;
    }
    el.noteInput.disabled = !hasSelection || isCustomerRole();
    el.noteSubmitBtn.disabled = !hasSelection || isCustomerRole();
    if (!hasSelection) {
      state.notes = [];
      renderNotesList();
    }
  }

  function clearMessages(container) {
    container.innerHTML = "";
  }

  function deliveryBadgeHtml(status) {
    if (status === "Persisted") {
      return `<span class="msg-delivery persisted" title="Đã được HistoryWorker lưu vào PostgreSQL"><svg width="10" height="10" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12"/></svg><span>Đã lưu</span></span>`;
    }
    return `<span class="msg-delivery realtime" title="Đã gửi thời gian thực qua SignalR, đang chờ HistoryWorker lưu DB"><svg width="9" height="9" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="9"/></svg><span>Trực tuyến</span></span>`;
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
        if (effectiveStatus === "Persisted") markMessagePersisted(container, msg.id);
        return;
      }
    }

    const div = document.createElement("div");
    div.className = `msg ${escapeHtml(msg.senderRole)}`;
    if (msg.id) div.setAttribute("data-msg-id", String(msg.id));
    const time = msg.sentAt ? new Date(msg.sentAt).toLocaleTimeString() : "";

    div.innerHTML = `
      <div class="msg-meta">
        <span class="msg-sender">${escapeHtml(msg.senderName)}</span>
        <span>(${escapeHtml(roleLabelVi(msg.senderRole))})</span>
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

  function starSvg(size, filled) {
    const fill = filled ? "currentColor" : "none";
    return `<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="${fill}" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" style="vertical-align:-2px"><polygon points="12 2 15.09 8.26 22 9.27 17 14.14 18.18 21.02 12 17.77 5.82 21.02 7 14.14 2 9.27 8.91 8.26 12 2"/></svg>`;
  }

  function getInitials(name) {
    const parts = String(name || "U").trim().split(/\s+/).filter(Boolean);
    if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
    return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
  }

  function groupName(id) {
    return `conversation:${String(id).replace(/-/g, "")}`;
  }

  function roleLabelVi(role) {
    const r = String(role || "").toLowerCase();
    if (r === "admin") return "QUẢN TRỊ";
    if (r === "agent") return "TƯ VẤN";
    if (r === "system") return "HỆ THỐNG";
    return "KHÁCH HÀNG";
  }

  function statusLabelVi(status) {
    if (status === "Waiting") return "Chờ tiếp nhận";
    if (status === "Active") return "Đang hỗ trợ";
    if (status === "Closed") return "Đã đóng";
    return status || "";
  }

  function priorityLabelVi(priority) {
    if (priority === "Urgent") return "Khẩn cấp";
    if (priority === "High") return "Cao";
    return "Bình thường";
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
    // Auth Gate
    el.tabLogin.addEventListener("click", () => switchAuthTab("login"));
    el.tabRegister.addEventListener("click", () => switchAuthTab("register"));
    el.loginForm.addEventListener("submit", (e) => {
      e.preventDefault();
      loginWithCredentials(el.loginEmail.value.trim(), el.loginPassword.value);
    });
    el.registerForm.addEventListener("submit", handleRegister);
    el.demoButtons.forEach((btn) => {
      btn.addEventListener("click", () => {
        const email = btn.getAttribute("data-demo-email");
        const pass = btn.getAttribute("data-demo-pass");
        el.loginEmail.value = email;
        el.loginPassword.value = pass;
        loginWithCredentials(email, pass);
      });
    });
    el.logoutBtn.addEventListener("click", () => handleLogout(true));

    // Admin Mode, Overview & Add Agent
    el.adminModeMonitor.addEventListener("click", () => setAdminMode("monitor"));
    el.adminModeSandbox.addEventListener("click", () => setAdminMode("sandbox"));
    el.refreshOverviewBtn.addEventListener("click", loadAdminOverview);
    el.openAddAgentBtn.addEventListener("click", () => {
      const isHidden = el.addAgentPanel.classList.contains("hidden");
      toggleAddAgentPanel(isHidden);
    });
    el.closeAddAgentBtn.addEventListener("click", () => toggleAddAgentPanel(false));
    el.cancelAddAgentBtn.addEventListener("click", () => toggleAddAgentPanel(false));
    el.addAgentForm.addEventListener("submit", handleAddAgent);

    // Sidebar Search & Category/Priority Filters
    el.convSearchInput.addEventListener("input", () => {
      const val = el.convSearchInput.value.trim();
      el.convSearchClearBtn.classList.toggle("hidden", val.length === 0);
      clearTimeout(state.searchDebounceTimer);
      state.searchDebounceTimer = setTimeout(() => {
        state.searchQuery = val;
        loadConversations({ autoSelect: false });
      }, 260);
    });
    el.convSearchClearBtn.addEventListener("click", () => {
      el.convSearchInput.value = "";
      el.convSearchClearBtn.classList.add("hidden");
      state.searchQuery = "";
      clearTimeout(state.searchDebounceTimer);
      loadConversations({ autoSelect: false });
    });
    el.convCategoryFilter.addEventListener("change", () => {
      state.categoryFilter = el.convCategoryFilter.value;
      loadConversations({ autoSelect: false });
    });
    el.convPriorityFilter.addEventListener("change", () => {
      state.priorityFilter = el.convPriorityFilter.value;
      loadConversations({ autoSelect: false });
    });

    // Internal Notes Drawer Toggle & Submit (Agent & Admin ONLY)
    el.toggleNotesBtn.addEventListener("click", async () => {
      if (isCustomerRole()) return;
      state.notesOpen = !state.notesOpen;
      el.notesDrawer.classList.toggle("hidden", !state.notesOpen);
      el.toggleNotesBtn.classList.toggle("active", state.notesOpen);
      if (state.notesOpen && state.selectedConvId) {
        await loadConversationNotes(state.selectedConvId);
      }
    });
    el.closeNotesDrawerBtn.addEventListener("click", () => {
      state.notesOpen = false;
      el.notesDrawer.classList.add("hidden");
      el.toggleNotesBtn.classList.remove("active");
    });
    el.noteForm.addEventListener("submit", submitConversationNote);

    // Agent Telemetry Drawer Toggle
    el.toggleTelemetryBtn.addEventListener("click", async () => {
      state.agentTelemetryOpen = !state.agentTelemetryOpen;
      el.telemetryCard.classList.toggle("hidden", !state.agentTelemetryOpen);
      if (state.agentTelemetryOpen && state.selectedConvId) {
        await loadTelemetry();
      }
    });

    // Queue & Chat
    el.refreshConvBtn.addEventListener("click", () => loadConversations({ autoSelect: false }));
    el.createConvForm.addEventListener("submit", createConversation);
    el.custComposer.addEventListener("submit", (e) => sendAs("Customer", e));
    el.agentComposer.addEventListener("submit", (e) => sendAs("Agent", e));
    el.agentJoinBtn.addEventListener("click", agentJoin);
    el.closeConvBtn.addEventListener("click", closeConversation);
    el.reopenConvBtn.addEventListener("click", reopenConversation);
    el.exportTxtBtn.addEventListener("click", () => exportTranscript("txt"));
    el.exportJsonBtn.addEventListener("click", () => exportTranscript("json"));
    el.transferAgentSelect.addEventListener("change", updateTransferButtonState);
    el.transferConvBtn.addEventListener("click", transferConversation);
    el.refreshTelemetryBtn.addEventListener("click", async () => {
      await Promise.all([loadTelemetry(), reconcilePersistedMessages()]);
    });

    // Typing Indicators
    el.custInput.addEventListener("input", () => notifyTyping("Customer", el.custInput.value.trim().length > 0));
    el.custInput.addEventListener("blur", () => notifyTyping("Customer", false));
    el.agentInput.addEventListener("input", () => notifyTyping("Agent", el.agentInput.value.trim().length > 0));
    el.agentInput.addEventListener("blur", () => notifyTyping("Agent", false));

    // Quick Replies
    el.quickChips.forEach((chip) => {
      chip.addEventListener("click", () => {
        const text = chip.getAttribute("data-reply") || "";
        if (!text || el.agentInput.disabled) return;
        el.agentInput.value = text;
        el.agentInput.focus();
        notifyTyping("Agent", true);
      });
    });

    // CSAT Star Picker
    el.csatStarBtns.forEach((btn) => {
      const val = Number(btn.getAttribute("data-star"));
      btn.addEventListener("mouseenter", () => updateCsatStarsVisual(val));
      btn.addEventListener("mouseleave", () => updateCsatStarsVisual(0));
      btn.addEventListener("click", () => {
        state.csatRating = val;
        updateCsatStarsVisual(0);
      });
    });
    el.csatSubmitBtn.addEventListener("click", submitCsatRating);

    // Copy Pills
    el.globalHubPill.addEventListener("click", () => {
      copyWithFeedback(el.globalHubPill, `${window.location.origin}/hubs/chat`, "SignalR Hub URL");
    });
    el.copyConvIdBtn.addEventListener("click", () => {
      if (state.selectedConvId) copyWithFeedback(el.copyConvIdBtn, state.selectedConvId, "Conversation ID");
    });
    el.agentCopyConvIdBtn.addEventListener("click", () => {
      if (state.selectedConvId) copyWithFeedback(el.agentCopyConvIdBtn, state.selectedConvId, "Conversation ID");
    });
    el.copySummaryRouteBtn.addEventListener("click", () => {
      const id = state.selectedConvId || "{id}";
      copyWithFeedback(el.copySummaryRouteBtn, `${window.location.origin}/conversations/${id}/summary`, "Summary Endpoint");
    });
    el.copyEventsRouteBtn.addEventListener("click", () => {
      const id = state.selectedConvId || "{id}";
      copyWithFeedback(el.copyEventsRouteBtn, `${window.location.origin}/conversations/${id}/events`, "Events Endpoint");
    });
  }

  document.addEventListener("DOMContentLoaded", async () => {
    initAppearanceControls();
    initCardSpotlights();
    bindEvents();
    await tryRestoreSession();
  });
})();
