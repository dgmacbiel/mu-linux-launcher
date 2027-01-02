(function () {
  const API_HOST = ["g-eduardo", "tail2167aa", "ts", "net"].join(".");
  const API_BASE = "https://" + API_HOST + "/mu-api";
  const GH_HOST = ["github", "com"].join(".");
  const GH_REPO = ["dgmacbiel", "mu-linux-launcher"].join("/");
  const REPO_BASE = "https://" + GH_HOST + "/" + GH_REPO;
  const LATEST_DL = REPO_BASE + "/releases/latest/download/";
  const MANIFEST_API_URL = "https://api." + GH_HOST + "/repos/" + GH_REPO + "/contents/manifest.json?ref=main";
  const MANIFEST_RAW_URL = "https://raw.githubusercontent.com/" + GH_REPO + "/main/manifest.json";
  const TOKEN_KEY = "mulinux_auth_token_v1";

  const dlWin = document.getElementById("dlWin");
  const dlLinuxAppImage = document.getElementById("dlLinuxAppImage");
  const dlLinuxBin = document.getElementById("dlLinuxBin");

  dlWin.href = LATEST_DL + "MuLinux-win-x64.exe";
  dlLinuxAppImage.href = LATEST_DL + "MuLinux-x86_64.AppImage";
  dlLinuxBin.href = LATEST_DL + "MuLinux-linux-x64";
  document.getElementById("dlReleases").href = REPO_BASE + "/releases/latest";
  document.getElementById("footerRepo").href = REPO_BASE;

  function applyOsDownloadHighlight() {
    const plat = (
      (navigator.userAgentData && navigator.userAgentData.platform) ||
      navigator.platform ||
      navigator.userAgent ||
      ""
    ).toLowerCase();
    const ua = (navigator.userAgent || "").toLowerCase();

    let detected = "windows";
    if (plat.includes("linux") || (ua.includes("linux") && !ua.includes("android"))) {
      detected = "linux";
    } else if (plat.includes("win") || ua.includes("windows")) {
      detected = "windows";
    }

    const items = [dlWin, dlLinuxAppImage, dlLinuxBin];
    items.forEach((el) => {
      if (!el) return;
      const isMatch = el.dataset.os === detected;
      el.classList.toggle("featured", isMatch);
      const tag = el.querySelector("[data-os-tag]");
      if (tag) {
        tag.classList.toggle("hidden", !isMatch);
      }
    });

    const hintEl = document.getElementById("downloadOsHint");
    if (hintEl) {
      if (detected === "linux") {
        hintEl.textContent = "Linux detectado — recomendamos o AppImage portátil destacado abaixo.";
      } else if (plat.includes("win") || ua.includes("windows")) {
        hintEl.textContent = "Windows detectado — recomendamos o executável 64-bit destacado abaixo.";
      }
    }
  }

  async function loadLauncherManifest() {
    let manifest = null;

    try {
      const res = await fetch(MANIFEST_API_URL, {
        headers: {
          "Accept": "application/vnd.github.raw+json",
          "X-GitHub-Api-Version": "2022-11-28"
        },
        cache: "no-store"
      });
      if (res.ok) {
        manifest = await res.json();
      }
    } catch (_) {}

    if (!manifest) {
      try {
        const res = await fetch(MANIFEST_RAW_URL + "?t=" + Math.floor(Date.now() / 1000), {
          cache: "no-store"
        });
        if (res.ok) {
          manifest = await res.json();
        }
      } catch (_) {}
    }

    if (!manifest || typeof manifest !== "object") return;

    if (manifest.windowsDownloadUrl) dlWin.href = manifest.windowsDownloadUrl;
    if (manifest.linuxAppImageDownloadUrl) dlLinuxAppImage.href = manifest.linuxAppImageDownloadUrl;
    if (manifest.linuxBinaryDownloadUrl) dlLinuxBin.href = manifest.linuxBinaryDownloadUrl;

    if (manifest.version) {
      const cleanVer = String(manifest.version).trim().replace(/^v/i, "");
      const badge = document.getElementById("launcherVersionBadge");
      if (badge) {
        badge.textContent = "Launcher v" + cleanVer;
      }
      const relTitle = document.getElementById("launcherReleaseTitle");
      if (relTitle) {
        relTitle.textContent = "Novidades da v" + cleanVer;
      }
    }

    if (manifest.clientVersion) {
      const cleanClient = "v" + String(manifest.clientVersion).trim().replace(/^v/i, "");
      document.querySelectorAll(".js-client-version").forEach((el) => {
        el.textContent = cleanClient;
      });
    }

    if (manifest.releaseNotes) {
      const box = document.getElementById("launcherReleaseBox");
      const notesEl = document.getElementById("launcherReleaseNotes");
      if (box && notesEl) {
        notesEl.textContent = String(manifest.releaseNotes).trim();
        box.classList.remove("hidden");
      }
    }
  }

  function setupCopyButtons() {
    document.querySelectorAll("[data-copy-target]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        const targetId = btn.getAttribute("data-copy-target");
        const pre = targetId ? document.getElementById(targetId) : null;
        if (!pre) return;
        const text = pre.textContent ? pre.textContent.trim() : "";
        if (!text) return;

        let copied = false;
        try {
          if (navigator.clipboard && navigator.clipboard.writeText) {
            await navigator.clipboard.writeText(text);
            copied = true;
          }
        } catch (_) {}

        if (!copied) {
          try {
            const ta = document.createElement("textarea");
            ta.value = text;
            ta.style.position = "fixed";
            ta.style.opacity = "0";
            document.body.appendChild(ta);
            ta.select();
            copied = document.execCommand("copy");
            document.body.removeChild(ta);
          } catch (_) {}
        }

        if (copied) {
          const prev = btn.textContent;
          btn.textContent = "Copiado!";
          btn.classList.add("copied");
          setTimeout(() => {
            btn.textContent = prev || "Copiar";
            btn.classList.remove("copied");
          }, 1800);
        }
      });
    });
  }

  const statusPill = document.getElementById("serverStatusPill");
  const statusText = document.getElementById("serverStatusText");
  const playersBadge = document.getElementById("serverPlayersBadge");
  const roomsList = document.getElementById("roomsList");

  // Auth-aware navigation & CTA elements
  const navLoginLink = document.getElementById("navLoginLink");
  const navRegisterLink = document.getElementById("navRegisterLink");
  const navMyAccountLink = document.getElementById("navMyAccountLink");
  const mobileLoginLink = document.getElementById("mobileLoginLink");
  const mobileRegisterLink = document.getElementById("mobileRegisterLink");
  const mobileMyAccountLink = document.getElementById("mobileMyAccountLink");
  const topbarUserChip = document.getElementById("topbarUserChip");
  const topbarUserName = document.getElementById("topbarUserName");
  const heroRegisterBtn = document.getElementById("heroRegisterBtn");
  const heroLoginBtn = document.getElementById("heroLoginBtn");
  const heroMyAccountBtn = document.getElementById("heroMyAccountBtn");
  const heroRankingBtn = document.getElementById("heroRankingBtn");

  const dashboardSection = document.getElementById("painel-conta");
  const authCardWrap = document.getElementById("authCardWrap");

  let isAuthenticated = false;
  let currentPage = "inicio";
  let rankingLoadedOnce = false;

  function escapeHtml(str) {
    return String(str ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function formatNum(n) {
    const num = Number(n || 0);
    return Number.isFinite(num) ? num.toLocaleString("pt-BR") : "0";
  }

  function formatDate(iso) {
    if (!iso) return "—";
    try {
      const d = new Date(iso);
      if (isNaN(d.getTime())) return "—";
      return d.toLocaleString("pt-BR", {
        day: "2-digit",
        month: "2-digit",
        year: "numeric",
        hour: "2-digit",
        minute: "2-digit"
      });
    } catch (_) {
      return "—";
    }
  }

  function formatLocalTime(iso) {
    if (!iso) return "—";
    try {
      const d = new Date(iso);
      if (isNaN(d.getTime())) return "—";
      return d.toLocaleTimeString("pt-BR", { hour: "2-digit", minute: "2-digit" });
    } catch (_) {
      return "—";
    }
  }

  function formatCountdown(ms) {
    const totalSec = Math.max(0, Math.floor(ms / 1000));
    const h = Math.floor(totalSec / 3600);
    const m = Math.floor((totalSec % 3600) / 60);
    const s = totalSec % 60;
    const pad = (v) => String(v).padStart(2, "0");
    return pad(h) + ":" + pad(m) + ":" + pad(s);
  }

  function showBoxFeedback(el, type, msg) {
    if (!msg) {
      el.className = "feedback";
      el.textContent = "";
      return;
    }
    el.className = "feedback show " + type;
    el.textContent = msg;
  }

  // ==================== AUTH STATE UI ====================
  function updateAuthVisibility(loggedIn, loginName) {
    isAuthenticated = !!loggedIn;

    // Completely hide Login / Register buttons & links when logged in
    navLoginLink.classList.toggle("hidden", isAuthenticated);
    navRegisterLink.classList.toggle("hidden", isAuthenticated);
    mobileLoginLink.classList.toggle("hidden", isAuthenticated);
    mobileRegisterLink.classList.toggle("hidden", isAuthenticated);

    navMyAccountLink.classList.toggle("hidden", !isAuthenticated);
    mobileMyAccountLink.classList.toggle("hidden", !isAuthenticated);
    topbarUserChip.classList.toggle("hidden", !isAuthenticated);

    heroRegisterBtn.classList.toggle("hidden", isAuthenticated);
    heroLoginBtn.classList.toggle("hidden", isAuthenticated);
    heroMyAccountBtn.classList.toggle("hidden", !isAuthenticated);
    heroRankingBtn.classList.toggle("hidden", !isAuthenticated);

    authCardWrap.classList.toggle("hidden", isAuthenticated);
    dashboardSection.classList.toggle("hidden", !isAuthenticated);

    if (isAuthenticated && loginName) {
      topbarUserName.textContent = loginName;
    }
  }

  // ==================== ROUTER (MULTI-PAGE SPA) ====================
  const PAGE_TITLES = {
    inicio: "MU LINUX — Season 6 Episode 3 | Portal Oficial",
    conta: "Minha Conta — MU LINUX",
    ranking: "Ranking — MU LINUX",
    tutorial: "Tutorial & End-Game — MU LINUX",
    download: "Download do Launcher — MU LINUX"
  };

  const HASH_ALIASES = {
    "": { page: "inicio" },
    "inicio": { page: "inicio" },
    "conta": { page: "conta" },
    "painel-conta": { page: "conta" },
    "login": { page: "conta", authTab: "login" },
    "cadastro": { page: "conta", authTab: "register" },
    "ranking": { page: "ranking" },
    "tutorial": { page: "tutorial" },
    "como-jogar": { page: "tutorial" },
    "download": { page: "download" }
  };

  function resolveRouteFromHash() {
    const raw = (window.location.hash || "").replace(/^#/, "").trim().toLowerCase();
    return HASH_ALIASES[raw] || { page: "inicio" };
  }

  function applyRoute(route, opts) {
    const targetPage = route.page || "inicio";
    currentPage = targetPage;

    if (isAuthenticated && (window.location.hash === "#login" || window.location.hash === "#cadastro")) {
      history.replaceState(null, "", "#conta");
    }

    if (targetPage === "conta" && !isAuthenticated && route.authTab) {
      setAuthTab(route.authTab);
    }

    document.querySelectorAll("[data-page]").forEach((sec) => {
      sec.classList.toggle("hidden", sec.dataset.page !== targetPage);
    });

    // Update active state on desktop & mobile nav
    document.querySelectorAll(".nav-links a[data-nav], .mobile-nav a[data-nav]").forEach((link) => {
      const isMatch = link.dataset.nav === targetPage;
      if (targetPage === "conta" && !isAuthenticated && link.dataset.authMode) {
        const activeAuthTab = panelLogin.classList.contains("hidden") ? "register" : "login";
        link.classList.toggle("active", link.dataset.authMode === activeAuthTab);
      } else {
        link.classList.toggle("active", isMatch);
      }
    });

    document.title = PAGE_TITLES[targetPage] || PAGE_TITLES.inicio;

    if (targetPage === "ranking" && !rankingLoadedOnce) {
      rankingLoadedOnce = true;
      loadRanking(true);
    }

    if (!opts || opts.scroll !== false) {
      window.scrollTo({ top: 0, behavior: "smooth" });
    }
  }

  function navigateTo(hash) {
    const clean = hash.startsWith("#") ? hash : "#" + hash;
    if (window.location.hash === clean) {
      applyRoute(resolveRouteFromHash());
    } else {
      window.location.hash = clean;
    }
  }

  window.addEventListener("hashchange", () => {
    applyRoute(resolveRouteFromHash());
  });

  document.addEventListener("click", (e) => {
    const link = e.target.closest("a[data-nav]");
    if (!link) return;
    const href = link.getAttribute("href");
    if (!href || !href.startsWith("#")) return;
    e.preventDefault();
    const authMode = link.dataset.authMode;
    if (authMode && !isAuthenticated) {
      setAuthTab(authMode);
    }
    navigateTo(href);
  });

  // ==================== SERVER STATUS & ROOMS ====================
  function renderRooms(data) {
    const servers = Array.isArray(data.servers) ? data.servers : [];
    if (servers.length === 0) {
      const online = !!data.online;
      roomsList.innerHTML =
        '<div class="room-item">' +
          '<div class="room-top">' +
            '<div class="room-name-wrap">' +
              '<span class="room-dot' + (online ? "" : " offline") + '"></span>' +
              '<span class="room-name">Debian</span>' +
            '</div>' +
            '<span class="room-count">' + (online ? "Online" : "Offline") + '</span>' +
          '</div>' +
          '<div class="room-bar"><div class="room-bar-fill" style="width: 0%;"></div></div>' +
          '<div class="room-meta"><span>Season 6 Episode 3</span><span>' + (online ? "Conectável" : "Em manutenção") + '</span></div>' +
        '</div>';
      return;
    }

    roomsList.innerHTML = servers.map((srv) => {
      const online = !!srv.online;
      const players = Math.max(0, Number(srv.players || 0));
      const maxP = Math.max(1, Number(srv.maxPlayers || 1000));
      const pct = Math.min(100, Math.round((players / maxP) * 100));
      const barWidth = online ? (players > 0 ? Math.max(3, pct) : 0) : 0;
      const loadLabel = !online
        ? "Offline"
        : pct >= 85
          ? "Lotada (" + pct + "%)"
          : pct >= 45
            ? "Movimentada (" + pct + "%)"
            : "Tranquila (" + pct + "%)";

      return (
        '<div class="room-item">' +
          '<div class="room-top">' +
            '<div class="room-name-wrap">' +
              '<span class="room-dot' + (online ? "" : " offline") + '"></span>' +
              '<span class="room-name">' + escapeHtml(srv.name || "Debian") + '</span>' +
              '<span class="badge ' + (online ? "badge-green" : "badge-red") + '">' + (online ? "Online" : "Offline") + '</span>' +
            '</div>' +
            '<span class="room-count">' + formatNum(players) + " / " + formatNum(maxP) + '</span>' +
          '</div>' +
          '<div class="room-bar">' +
            '<div class="room-bar-fill" style="width: ' + barWidth + '%;"></div>' +
          '</div>' +
          '<div class="room-meta">' +
            '<span>Season 6 • PvP Ativo</span>' +
            '<span>' + escapeHtml(loadLabel) + '</span>' +
          '</div>' +
        '</div>'
      );
    }).join("");
  }

  async function checkServerStatus() {
    try {
      const res = await fetch(API_BASE + "/status", { method: "GET", cache: "no-store" });
      if (!res.ok) throw new Error("status_error");
      const data = await res.json();
      statusPill.classList.remove("online", "offline");
      const hasPlayerCount = typeof data.onlinePlayers === "number" && Number.isFinite(data.onlinePlayers);

      if (data.online) {
        statusPill.classList.add("online");
        if (hasPlayerCount) {
          const count = Math.max(0, Math.floor(data.onlinePlayers));
          statusText.textContent = "Online";
          playersBadge.textContent = formatNum(count) + (count === 1 ? " jogador" : " jogadores");
          playersBadge.classList.remove("hidden");
          const tipLines = [];
          if (typeof data.maxPlayers === "number" && data.maxPlayers > 0) {
            tipLines.push("MU LINUX • " + formatNum(count) + " / " + formatNum(data.maxPlayers) + " jogadores online");
          } else {
            tipLines.push("MU LINUX • " + formatNum(count) + (count === 1 ? " jogador online" : " jogadores online"));
          }
          if (Array.isArray(data.servers) && data.servers.length > 0) {
            for (const srv of data.servers) {
              const srvState = srv.online ? "Online" : "Offline";
              const srvCap = srv.maxPlayers > 0
                ? formatNum(srv.players) + "/" + formatNum(srv.maxPlayers)
                : formatNum(srv.players);
              tipLines.push((srv.name || "Debian") + ": " + srvState + " (" + srvCap + ")");
            }
          }
          statusPill.title = tipLines.join("\n");
        } else {
          statusText.textContent = "Servidor Online";
          playersBadge.textContent = "";
          playersBadge.classList.add("hidden");
          statusPill.title = "MU LINUX • Servidor Online";
        }
      } else if (data.registrationOpen) {
        statusPill.classList.add("online");
        statusText.textContent = "Cadastro Ativo";
        playersBadge.textContent = "";
        playersBadge.classList.add("hidden");
        statusPill.title = "Cadastro aberto; servidor de jogo indisponível no momento";
      } else {
        statusPill.classList.add("offline");
        statusText.textContent = "Em Manutenção";
        playersBadge.textContent = "";
        playersBadge.classList.add("hidden");
        statusPill.title = "Servidor em manutenção";
      }

      renderRooms(data);
    } catch (_) {
      statusPill.classList.remove("online");
      statusPill.classList.add("offline");
      statusText.textContent = "Servidor Offline";
      playersBadge.textContent = "";
      playersBadge.classList.add("hidden");
      statusPill.title = "Não foi possível consultar o status do servidor";
      renderRooms({ online: false, servers: [] });
    }
  }

  checkServerStatus();
  setInterval(checkServerStatus, 30000);

  // ==================== LIVE EVENTS SCHEDULE ====================
  const eventsListEl = document.getElementById("eventsList");
  const eventsFiltersEl = document.getElementById("eventsFilters");
  const eventsFeedbackEl = document.getElementById("eventsFeedback");
  const refreshEventsBtn = document.getElementById("refreshEventsBtn");

  let cachedEvents = [];
  let eventsCategory = "all";
  let serverClockOffsetMs = 0;
  let eventsRefetchPending = false;

  function getCategoryBadgeClass(cat) {
    if (cat === "minigame") return "badge-blue";
    if (cat === "invasion") return "badge-red";
    return "badge-purple";
  }

  function renderEventsList() {
    const filtered = cachedEvents.filter((ev) => {
      if (eventsCategory === "all") return true;
      return ev.category === eventsCategory;
    });

    if (filtered.length === 0) {
      eventsListEl.innerHTML = '<div class="ranking-empty">Nenhum evento agendado nesta categoria no momento.</div>';
      return;
    }

    const nowMs = Date.now() + serverClockOffsetMs;
    eventsListEl.innerHTML = filtered.map((ev, idx) => {
      const targetMs = ev.nextStartUtc ? Date.parse(ev.nextStartUtc) : NaN;
      let diffMs = Number.isFinite(targetMs) ? (targetMs - nowMs) : NaN;
      let rowClass = "";
      let countdownText = "Sem horário";
      let hourText = ev.serverName || "Debian";

      if (Number.isFinite(diffMs)) {
        if (diffMs <= 0) {
          rowClass = "live";
          countdownText = "Iniciando!";
        } else if (diffMs <= 15 * 60 * 1000) {
          rowClass = "soon";
          countdownText = formatCountdown(diffMs);
        } else {
          countdownText = formatCountdown(diffMs);
        }
        hourText = "Às " + formatLocalTime(ev.nextStartUtc) + " • " + (ev.serverName || "Debian");
      }

      return (
        '<div class="event-row ' + rowClass + '" data-event-idx="' + idx + '" data-target-ms="' + (Number.isFinite(targetMs) ? targetMs : "") + '">' +
          '<div>' +
            '<div class="event-title-line">' +
              '<span class="event-name">' + escapeHtml(ev.name) + '</span>' +
              '<span class="badge ' + getCategoryBadgeClass(ev.category) + '">' + escapeHtml(ev.categoryLabel || "Evento") + '</span>' +
            '</div>' +
            '<div class="event-desc">' + escapeHtml(ev.description || "") + '</div>' +
            '<div class="event-loc">Local: ' + escapeHtml(ev.location || "Servidor") + '</div>' +
          '</div>' +
          '<div class="event-time-col">' +
            '<span class="event-countdown" data-countdown>' + escapeHtml(countdownText) + '</span>' +
            '<span class="event-hour">' + escapeHtml(hourText) + '</span>' +
          '</div>' +
        '</div>'
      );
    }).join("");
  }

  function tickEventCountdowns() {
    if (!cachedEvents.length) return;
    const nowMs = Date.now() + serverClockOffsetMs;
    let needsRefresh = false;

    eventsListEl.querySelectorAll(".event-row[data-target-ms]").forEach((row) => {
      const rawTarget = row.getAttribute("data-target-ms");
      if (!rawTarget) return;
      const targetMs = Number(rawTarget);
      if (!Number.isFinite(targetMs)) return;

      const diffMs = targetMs - nowMs;
      const cdEl = row.querySelector("[data-countdown]");
      if (!cdEl) return;

      row.classList.remove("live", "soon");
      if (diffMs <= 0) {
        row.classList.add("live");
        cdEl.textContent = "Iniciando!";
        if (diffMs < -20000) {
          needsRefresh = true;
        }
      } else {
        if (diffMs <= 15 * 60 * 1000) {
          row.classList.add("soon");
        }
        cdEl.textContent = formatCountdown(diffMs);
      }
    });

    if (needsRefresh && !eventsRefetchPending) {
      eventsRefetchPending = true;
      loadEvents(false).finally(() => {
        eventsRefetchPending = false;
      });
    }
  }

  async function loadEvents(showSpinner) {
    showBoxFeedback(eventsFeedbackEl, "", "");
    if (showSpinner) {
      eventsListEl.innerHTML = '<div class="ranking-empty">Carregando agenda de eventos...</div>';
    }
    refreshEventsBtn.disabled = true;

    try {
      const res = await fetch(API_BASE + "/events", {
        method: "GET",
        headers: { "Accept": "application/json" },
        cache: "no-store"
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok || !data.ok) {
        throw new Error(data.message || "Não foi possível consultar os eventos agora.");
      }
      if (data.serverTimeUtc) {
        const srvNow = Date.parse(data.serverTimeUtc);
        if (Number.isFinite(srvNow)) {
          serverClockOffsetMs = srvNow - Date.now();
        }
      }
      cachedEvents = Array.isArray(data.events) ? data.events : [];
      renderEventsList();
    } catch (err) {
      if (!cachedEvents.length) {
        eventsListEl.innerHTML = '<div class="ranking-empty">Agenda de eventos indisponível no momento.</div>';
      }
      showBoxFeedback(eventsFeedbackEl, "error", (err && err.message) || "Erro ao carregar agenda de eventos.");
    } finally {
      refreshEventsBtn.disabled = false;
    }
  }

  eventsFiltersEl.querySelectorAll("[data-event-cat]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const next = btn.dataset.eventCat || "all";
      if (next === eventsCategory) return;
      eventsCategory = next;
      eventsFiltersEl.querySelectorAll("[data-event-cat]").forEach((b) => {
        b.classList.toggle("active", b === btn);
      });
      renderEventsList();
    });
  });

  refreshEventsBtn.addEventListener("click", () => loadEvents(false));
  loadEvents(true);
  setInterval(tickEventCountdowns, 1000);
  setInterval(() => loadEvents(false), 60000);

  // ==================== AUTH TABS & PASSWORD TOGGLES ====================
  const tabBtnLogin = document.getElementById("tabBtnLogin");
  const tabBtnRegister = document.getElementById("tabBtnRegister");
  const panelLogin = document.getElementById("panelLogin");
  const panelRegister = document.getElementById("panelRegister");

  function setAuthTab(tab) {
    const isLogin = tab === "login";
    tabBtnLogin.classList.toggle("active", isLogin);
    tabBtnLogin.setAttribute("aria-selected", String(isLogin));
    tabBtnRegister.classList.toggle("active", !isLogin);
    tabBtnRegister.setAttribute("aria-selected", String(!isLogin));
    panelLogin.classList.toggle("hidden", !isLogin);
    panelRegister.classList.toggle("hidden", isLogin);
  }

  tabBtnLogin.addEventListener("click", () => {
    setAuthTab("login");
    if (currentPage === "conta" && !isAuthenticated) {
      applyRoute({ page: "conta", authTab: "login" }, { scroll: false });
    }
  });

  tabBtnRegister.addEventListener("click", () => {
    setAuthTab("register");
    if (currentPage === "conta" && !isAuthenticated) {
      applyRoute({ page: "conta", authTab: "register" }, { scroll: false });
    }
  });

  document.querySelectorAll(".toggle-pw").forEach((btn) => {
    btn.addEventListener("click", () => {
      const target = document.getElementById(btn.dataset.target);
      if (!target) return;
      const isPassword = target.type === "password";
      target.type = isPassword ? "text" : "password";
      btn.textContent = isPassword ? "Ocultar" : "Mostrar";
    });
  });

  // ==================== ACCOUNT DASHBOARD ====================
  const dashLoginName = document.getElementById("dashLoginName");
  const dashAccountState = document.getElementById("dashAccountState");
  const dashSubtitle = document.getElementById("dashSubtitle");
  const dashFeedback = document.getElementById("dashFeedback");
  const accountMetrics = document.getElementById("accountMetrics");
  const charsCountText = document.getElementById("charsCountText");
  const charactersGrid = document.getElementById("charactersGrid");
  const refreshAccountBtn = document.getElementById("refreshAccountBtn");
  const logoutBtn = document.getElementById("logoutBtn");
  const toggleChangePwBtn = document.getElementById("toggleChangePwBtn");
  const changePasswordBox = document.getElementById("changePasswordBox");
  const changePasswordForm = document.getElementById("changePasswordForm");
  const changePwFeedback = document.getElementById("changePwFeedback");
  const changePwSubmitBtn = document.getElementById("changePwSubmitBtn");
  const cancelChangePwBtn = document.getElementById("cancelChangePwBtn");

  function renderDashboard(account, characters) {
    const loginLabel = account.loginName || "Minha Conta";
    dashLoginName.textContent = loginLabel;
    updateAuthVisibility(true, loginLabel);

    const st = Number(account.state || 0);
    dashAccountState.textContent = account.stateLabel || "Normal";
    dashAccountState.className = "badge " + (st >= 4 ? "badge-red" : st >= 2 ? "badge-blue" : "badge-green");

    const subParts = [];
    if (account.email) subParts.push("E-mail: " + account.email);
    subParts.push("Cadastro: " + formatDate(account.registrationDate));
    subParts.push("Último acesso: " + formatDate(account.lastSeenDate));
    dashSubtitle.textContent = subParts.join("  •  ");

    const metrics = [
      { label: "Zen no Baú", value: formatNum(account.vaultZen) + " Zen", gold: true },
      { label: "WCoinC", value: formatNum(account.wCoinC), gold: false },
      { label: "WCoinP", value: formatNum(account.wCoinP), gold: false },
      { label: "Goblin Points", value: formatNum(account.goblinPoints), gold: false },
      { label: "Baú Estendido", value: account.isVaultExtended ? "Sim" : "Não", gold: false }
    ];

    accountMetrics.innerHTML = metrics.map((m) => (
      '<div class="metric-box">' +
        '<span class="label">' + escapeHtml(m.label) + '</span>' +
        '<span class="value' + (m.gold ? " gold" : "") + '">' + escapeHtml(m.value) + '</span>' +
      '</div>'
    )).join("");

    const list = Array.isArray(characters) ? characters : [];
    charsCountText.textContent = list.length === 1 ? "1 personagem" : list.length + " personagens";

    if (list.length === 0) {
      charactersGrid.innerHTML =
        '<div class="empty-chars">Nenhum personagem criado ainda nesta conta. Abra o launcher do MU LINUX, entre na sala Debian e crie seu primeiro herói!</div>';
      return;
    }

    charactersGrid.innerHTML = list.map((ch) => {
      const badges = ['<span class="badge">Lv. ' + escapeHtml(ch.level) + '</span>'];
      if (ch.masterLevel > 0 || ch.isMasterClass) {
        badges.push('<span class="badge badge-blue">ML ' + escapeHtml(ch.masterLevel) + '</span>');
      }
      if (ch.resets > 0) {
        badges.push('<span class="badge badge-green">' + escapeHtml(ch.resets) + ' Resets</span>');
      }
      if (ch.pkCount > 0) {
        badges.push('<span class="badge badge-red">PK ' + escapeHtml(ch.pkCount) + '</span>');
      }

      const stats = ch.stats || {};
      const statItems = [
        { k: "FOR", v: stats.strength },
        { k: "AGI", v: stats.agility },
        { k: "VIT", v: stats.vitality },
        { k: "ENE", v: stats.energy }
      ];
      if (ch.showLeadership) {
        statItems.push({ k: "CMD", v: stats.leadership });
      }

      const freePts = formatNum(ch.levelUpPoints) +
        (ch.masterLevelUpPoints > 0 ? " (+ " + formatNum(ch.masterLevelUpPoints) + " ML)" : "");

      const guildText = ch.guildName
        ? ch.guildName + (ch.guildRole ? " (" + ch.guildRole + ")" : "")
        : "Sem guilda";

      const equipped = Array.isArray(ch.equippedItems) ? ch.equippedItems : [];
      let equipHtml = "";
      if (equipped.length > 0) {
        const rows = equipped.map((it) => {
          const lvl = it.level > 0 ? ' <span class="lvl">+' + escapeHtml(it.level) + '</span>' : "";
          const extras = [];
          if (it.hasSkill) extras.push("Skill");
          if (it.socketCount > 0) extras.push(it.socketCount + " Socket" + (it.socketCount > 1 ? "s" : ""));
          const extraHtml = extras.length ? ' <span class="extra">[' + escapeHtml(extras.join(" • ")) + ']</span>' : "";
          return (
            '<li>' +
              '<span class="equip-slot">' + escapeHtml(it.slotName) + '</span>' +
              '<span class="equip-name">' + escapeHtml(it.name) + lvl + extraHtml + '</span>' +
            '</li>'
          );
        }).join("");
        equipHtml =
          '<details>' +
            '<summary>Itens equipados (' + equipped.length + ')</summary>' +
            '<ul class="equip-list">' + rows + '</ul>' +
          '</details>';
      } else {
        equipHtml = '<div style="font-size: 0.8rem; color: var(--text-dim);">Nenhum item equipado no momento.</div>';
      }

      return (
        '<div class="char-card">' +
          '<div class="char-top">' +
            '<div>' +
              '<div class="char-name">' + escapeHtml(ch.name) + '</div>' +
              '<div class="char-class">' + escapeHtml(ch.className) + '</div>' +
            '</div>' +
            '<div class="char-badges">' + badges.join("") + '</div>' +
          '</div>' +
          '<div class="char-info-list">' +
            '<div class="char-info-item"><span>Localização</span><strong>' + escapeHtml(ch.mapName) + ' (' + escapeHtml(ch.positionX) + ', ' + escapeHtml(ch.positionY) + ')</strong></div>' +
            '<div class="char-info-item"><span>Zen na Mochila</span><strong>' + escapeHtml(formatNum(ch.zen)) + '</strong></div>' +
            '<div class="char-info-item"><span>Pontos Livres</span><strong>' + escapeHtml(freePts) + '</strong></div>' +
            '<div class="char-info-item"><span>Guilda</span><strong>' + escapeHtml(guildText) + '</strong></div>' +
            '<div class="char-info-item"><span>Experiência</span><strong>' + escapeHtml(formatNum(ch.experience)) + '</strong></div>' +
            '<div class="char-info-item"><span>Itens na Mochila</span><strong>' + escapeHtml(formatNum(ch.inventoryItemCount)) + '</strong></div>' +
          '</div>' +
          '<div class="stats-grid' + (ch.showLeadership ? " has-cmd" : "") + '">' +
            statItems.map((s) => (
              '<div class="stat-pill"><span>' + s.k + '</span><strong>' + escapeHtml(formatNum(s.v)) + '</strong></div>'
            )).join("") +
          '</div>' +
          equipHtml +
        '</div>'
      );
    }).join("");

    applyRoute({ page: currentPage }, { scroll: false });
  }

  function closeChangePwBox() {
    changePasswordBox.classList.add("hidden");
    changePasswordForm.reset();
    showBoxFeedback(changePwFeedback, "", "");
  }

  function clearSession() {
    try { localStorage.removeItem(TOKEN_KEY); } catch (_) {}
    updateAuthVisibility(false, "");
    closeChangePwBox();
    showBoxFeedback(dashFeedback, "", "");
    applyRoute({ page: currentPage }, { scroll: false });
  }

  async function loadCurrentSession(silent) {
    let token = null;
    try { token = localStorage.getItem(TOKEN_KEY); } catch (_) {}
    if (!token) {
      updateAuthVisibility(false, "");
      return;
    }

    if (!silent) {
      refreshAccountBtn.disabled = true;
      refreshAccountBtn.textContent = "Atualizando...";
      showBoxFeedback(dashFeedback, "", "");
    }

    try {
      const res = await fetch(API_BASE + "/me", {
        method: "GET",
        headers: { "Authorization": "Bearer " + token, "Accept": "application/json" },
        cache: "no-store"
      });
      const data = await res.json().catch(() => ({}));
      if (res.ok && data.ok && data.account) {
        renderDashboard(data.account, data.characters);
      } else if (res.status === 401) {
        clearSession();
      } else if (!silent) {
        showBoxFeedback(dashFeedback, "error", data.message || "Não foi possível atualizar os dados agora.");
      }
    } catch (_) {
      if (!silent) {
        showBoxFeedback(dashFeedback, "error", "Sem conexão com o servidor para atualizar os dados.");
      }
    } finally {
      if (!silent) {
        refreshAccountBtn.disabled = false;
        refreshAccountBtn.textContent = "Atualizar dados";
      }
    }
  }

  refreshAccountBtn.addEventListener("click", () => loadCurrentSession(false));
  logoutBtn.addEventListener("click", () => {
    clearSession();
    setAuthTab("login");
    navigateTo("#login");
  });

  toggleChangePwBtn.addEventListener("click", () => {
    const opening = changePasswordBox.classList.contains("hidden");
    if (opening) {
      showBoxFeedback(changePwFeedback, "", "");
      changePasswordBox.classList.remove("hidden");
      document.getElementById("curPassword").focus();
    } else {
      closeChangePwBox();
    }
  });

  cancelChangePwBtn.addEventListener("click", closeChangePwBox);

  const LOGIN_RE = /^[\x21-\x7E]{3,10}$/;
  const PASS_RE = /^[\x20-\x7E]{3,20}$/;
  const EMAIL_RE = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;
  const CODE_RE = /^\d{7}$/;

  changePasswordForm.addEventListener("submit", async (e) => {
    e.preventDefault();
    showBoxFeedback(changePwFeedback, "", "");
    showBoxFeedback(dashFeedback, "", "");

    let token = null;
    try { token = localStorage.getItem(TOKEN_KEY); } catch (_) {}
    if (!token) {
      clearSession();
      setAuthTab("login");
      showBoxFeedback(loginFeedback, "error", "Sua sessão expirou. Faça login novamente.");
      return;
    }

    const currentPassword = document.getElementById("curPassword").value;
    const newPassword = document.getElementById("newPassword").value;
    const confirmNewPassword = document.getElementById("confirmNewPassword").value;

    if (!currentPassword) {
      showBoxFeedback(changePwFeedback, "error", "Informe sua senha atual.");
      return;
    }
    if (!PASS_RE.test(newPassword)) {
      showBoxFeedback(changePwFeedback, "error", "A nova senha deve ter entre 3 e 20 caracteres ASCII imprimíveis.");
      return;
    }
    if (newPassword !== confirmNewPassword) {
      showBoxFeedback(changePwFeedback, "error", "A confirmação da nova senha não coincide.");
      return;
    }
    if (newPassword === currentPassword) {
      showBoxFeedback(changePwFeedback, "error", "A nova senha precisa ser diferente da senha atual.");
      return;
    }

    changePwSubmitBtn.disabled = true;
    changePwSubmitBtn.textContent = "Salvando...";

    try {
      const res = await fetch(API_BASE + "/change-password", {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "Accept": "application/json",
          "Authorization": "Bearer " + token
        },
        body: JSON.stringify({ currentPassword, newPassword })
      });
      const data = await res.json().catch(() => ({}));

      if (res.ok && data.ok) {
        if (data.token) {
          try { localStorage.setItem(TOKEN_KEY, data.token); } catch (_) {}
        }
        closeChangePwBox();
        showBoxFeedback(dashFeedback, "success", data.message || "Senha alterada com sucesso!");
      } else if (res.status === 401) {
        clearSession();
        setAuthTab("login");
        showBoxFeedback(loginFeedback, "error", data.message || "Sessão expirada. Faça login novamente.");
      } else {
        showBoxFeedback(changePwFeedback, "error", data.message || data.detail || "Não foi possível alterar a senha.");
      }
    } catch (_) {
      showBoxFeedback(changePwFeedback, "error", "Sem conexão com o servidor no momento. Tente novamente em instantes.");
    } finally {
      changePwSubmitBtn.disabled = false;
      changePwSubmitBtn.textContent = "Salvar Nova Senha";
    }
  });

  // Login form
  const loginForm = document.getElementById("loginForm");
  const loginSubmitBtn = document.getElementById("loginSubmitBtn");
  const loginFeedback = document.getElementById("loginFeedback");

  loginForm.addEventListener("submit", async (e) => {
    e.preventDefault();
    showBoxFeedback(loginFeedback, "", "");

    const loginName = document.getElementById("loginUser").value.trim();
    const password = document.getElementById("loginPass").value;

    if (!loginName || !password) {
      showBoxFeedback(loginFeedback, "error", "Informe seu login e sua senha.");
      return;
    }

    loginSubmitBtn.disabled = true;
    loginSubmitBtn.textContent = "Entrando...";

    try {
      const res = await fetch(API_BASE + "/login", {
        method: "POST",
        headers: { "Content-Type": "application/json", "Accept": "application/json" },
        body: JSON.stringify({ loginName, password })
      });
      const data = await res.json().catch(() => ({}));
      if (res.ok && data.ok && data.token && data.account) {
        try { localStorage.setItem(TOKEN_KEY, data.token); } catch (_) {}
        loginForm.reset();
        renderDashboard(data.account, data.characters);
        navigateTo("#conta");
      } else {
        showBoxFeedback(loginFeedback, "error", data.message || data.detail || "Login ou senha incorretos.");
      }
    } catch (_) {
      showBoxFeedback(loginFeedback, "error", "Sem conexão com o servidor no momento. Tente novamente em instantes.");
    } finally {
      loginSubmitBtn.disabled = false;
      loginSubmitBtn.textContent = "Entrar e Ver Personagens";
    }
  });

  // Register form
  const form = document.getElementById("registerForm");
  const submitBtn = document.getElementById("submitBtn");
  const feedback = document.getElementById("formFeedback");

  form.addEventListener("submit", async (e) => {
    e.preventDefault();
    showBoxFeedback(feedback, "", "");

    const loginName = document.getElementById("loginName").value.trim();
    const password = document.getElementById("password").value;
    const confirmPassword = document.getElementById("confirmPassword").value;
    const email = document.getElementById("email").value.trim();
    const securityCode = document.getElementById("securityCode").value.trim();
    const website = document.getElementById("website").value;

    if (!LOGIN_RE.test(loginName)) {
      showBoxFeedback(feedback, "error", "O login deve ter entre 3 e 10 caracteres ASCII sem espaços ou acentos.");
      return;
    }
    if (!PASS_RE.test(password)) {
      showBoxFeedback(feedback, "error", "A senha deve ter entre 3 e 20 caracteres ASCII imprimíveis.");
      return;
    }
    if (password !== confirmPassword) {
      showBoxFeedback(feedback, "error", "As senhas não coincidem. Confira e tente novamente.");
      return;
    }
    if (email && !EMAIL_RE.test(email)) {
      showBoxFeedback(feedback, "error", "Informe um endereço de e-mail válido ou deixe o campo em branco.");
      return;
    }
    if (securityCode && !CODE_RE.test(securityCode)) {
      showBoxFeedback(feedback, "error", "O código de exclusão deve conter exatamente 7 números (ou ficar vazio).");
      return;
    }

    submitBtn.disabled = true;
    submitBtn.textContent = "Criando conta...";

    try {
      const res = await fetch(API_BASE + "/register", {
        method: "POST",
        headers: { "Content-Type": "application/json", "Accept": "application/json" },
        body: JSON.stringify({ loginName, password, email, securityCode, website })
      });

      const data = await res.json().catch(() => ({}));
      if (res.ok && data.ok) {
        showBoxFeedback(feedback, "success", data.message || ('Conta "' + loginName + '" criada com sucesso!'));
        form.reset();
      } else {
        const msg = data.message || data.detail || "Não foi possível criar a conta. Tente novamente.";
        showBoxFeedback(feedback, "error", msg);
      }
    } catch (_) {
      showBoxFeedback(feedback, "error", "Sem conexão com o servidor de cadastro no momento. Tente novamente em instantes.");
    } finally {
      submitBtn.disabled = false;
      submitBtn.textContent = "Criar Conta no MU LINUX";
    }
  });

  // ==================== RANKING ====================
  const rankingTabChars = document.getElementById("rankingTabChars");
  const rankingTabGuilds = document.getElementById("rankingTabGuilds");
  const rankingCharControls = document.getElementById("rankingCharControls");
  const rankingGuildControls = document.getElementById("rankingGuildControls");
  const rankingCharTableWrap = document.getElementById("rankingCharTableWrap");
  const rankingGuildTableWrap = document.getElementById("rankingGuildTableWrap");
  const rankingTableBody = document.getElementById("rankingTableBody");
  const rankingGuildTableBody = document.getElementById("rankingGuildTableBody");
  const rankingUpdatedText = document.getElementById("rankingUpdatedText");
  const rankingFeedback = document.getElementById("rankingFeedback");
  const refreshRankingBtn = document.getElementById("refreshRankingBtn");
  const rankingClassFilters = document.getElementById("rankingClassFilters");
  const rankingSortGroup = document.getElementById("rankingSortGroup");
  const rankingGuildSortGroup = document.getElementById("rankingGuildSortGroup");
  const rankingSearchInput = document.getElementById("rankingSearchInput");
  const rankingSearchClear = document.getElementById("rankingSearchClear");

  const MU_GUILD_PALETTE = [
    null,
    "#000000", "#8c8a8d", "#ffffff", "#fe0000",
    "#ff8a00", "#ffff00", "#8cff01", "#00ff00",
    "#01ff8d", "#00ffff", "#008aff", "#0000fe",
    "#8c00ff", "#ff00fe", "#ff008c"
  ];

  let rankingTab = "characters";
  let rankingClass = "all";
  let rankingSort = "resets";
  let rankingGuildSort = "score";
  let rankingCharQuery = "";
  let rankingGuildQuery = "";
  let rankingSearchTimer = null;
  let rankingRequestSeq = 0;

  function renderGuildEmblemSvg(logoHex) {
    if (!logoHex || typeof logoHex !== "string" || logoHex.length < 64) {
      return '<span class="guild-emblem" aria-hidden="true"></span>';
    }
    const rects = [];
    for (let i = 0; i < 64; i++) {
      const nibble = parseInt(logoHex[i], 16);
      if (!Number.isFinite(nibble) || nibble <= 0 || nibble >= MU_GUILD_PALETTE.length) continue;
      const color = MU_GUILD_PALETTE[nibble];
      if (!color) continue;
      const x = i % 8;
      const y = Math.floor(i / 8);
      rects.push('<rect x="' + x + '" y="' + y + '" width="1" height="1" fill="' + color + '"/>');
    }
    return (
      '<svg class="guild-emblem" viewBox="0 0 8 8" shape-rendering="crispEdges" aria-hidden="true">' +
        rects.join("") +
      "</svg>"
    );
  }

  function updateSearchClearButton() {
    rankingSearchClear.classList.toggle("hidden", !rankingSearchInput.value.trim());
  }

  function renderCharacterRanking(data) {
    const players = Array.isArray(data.players) ? data.players : [];
    const total = Number(data.totalCharacters || players.length || 0);
    const q = (data.query || "").trim();
    const countLabel = q
      ? (total === 1 ? "1 resultado" : formatNum(total) + " resultados")
      : (total === 1 ? "1 personagem" : formatNum(total) + " personagens");
    rankingUpdatedText.textContent = countLabel + " • Atualizado " + formatDate(data.updatedAt);

    if (players.length === 0) {
      const emptyMsg = q
        ? 'Nenhum personagem encontrado para "' + escapeHtml(q) + '".'
        : "Nenhum personagem encontrado para este filtro.";
      rankingTableBody.innerHTML = '<tr><td colspan="7" class="ranking-empty">' + emptyMsg + "</td></tr>";
      return;
    }

    rankingTableBody.innerHTML = players.map((p) => {
      const rankNum = Number(p.rank || 0);
      const posClass = rankNum === 1 ? "top-1" : rankNum === 2 ? "top-2" : rankNum === 3 ? "top-3" : "";
      const mlBadge = Number(p.masterLevel || 0) > 0
        ? '<span class="rank-ml">+' + escapeHtml(p.masterLevel) + " ML</span>"
        : "";
      const guildHtml = p.guildName
        ? '<button type="button" class="rank-guild-link" data-jump-guild="' + escapeHtml(p.guildName) + '">' + escapeHtml(p.guildName) + "</button>"
        : "—";

      return (
        "<tr>" +
          '<td><span class="rank-pos ' + posClass + '">#' + escapeHtml(rankNum) + "</span></td>" +
          '<td><span class="rank-char-name">' + escapeHtml(p.name) + "</span></td>" +
          "<td>" + escapeHtml(p.className) + "</td>" +
          '<td class="num"><span class="rank-resets">' + formatNum(p.resets) + "</span></td>" +
          '<td class="num">' + escapeHtml(p.level) + mlBadge + "</td>" +
          '<td class="rank-guild">' + guildHtml + "</td>" +
          '<td class="rank-map">' + escapeHtml(p.mapName || "Lorencia") + "</td>" +
        "</tr>"
      );
    }).join("");
  }

  function renderGuildRanking(data) {
    const guilds = Array.isArray(data.guilds) ? data.guilds : [];
    const total = Number(data.totalGuilds || guilds.length || 0);
    const q = (data.query || "").trim();
    const countLabel = q
      ? (total === 1 ? "1 resultado" : formatNum(total) + " resultados")
      : (total === 1 ? "1 guilda" : formatNum(total) + " guildas");
    rankingUpdatedText.textContent = countLabel + " • Atualizado " + formatDate(data.updatedAt);

    if (guilds.length === 0) {
      const emptyMsg = q
        ? 'Nenhuma guilda encontrada para "' + escapeHtml(q) + '".'
        : "Nenhuma guilda criada ainda no servidor.";
      rankingGuildTableBody.innerHTML = '<tr><td colspan="7" class="ranking-empty">' + emptyMsg + "</td></tr>";
      return;
    }

    rankingGuildTableBody.innerHTML = guilds.map((g) => {
      const rankNum = Number(g.rank || 0);
      const posClass = rankNum === 1 ? "top-1" : rankNum === 2 ? "top-2" : rankNum === 3 ? "top-3" : "";
      const allianceBadge = g.allianceName
        ? '<span class="guild-alliance-tag">Aliança: ' + escapeHtml(g.allianceName) + "</span>"
        : "";
      const masterText = g.masterName
        ? escapeHtml(g.masterName) + (g.masterClass ? ' <span class="rank-map">(' + escapeHtml(g.masterClass) + ")</span>" : "")
        : "—";

      return (
        "<tr>" +
          '<td><span class="rank-pos ' + posClass + '">#' + escapeHtml(rankNum) + "</span></td>" +
          '<td><span class="guild-name-cell">' + renderGuildEmblemSvg(g.logoHex) + '<span class="rank-char-name">' + escapeHtml(g.name) + "</span>" + allianceBadge + "</span></td>" +
          "<td>" + masterText + "</td>" +
          '<td class="num"><span class="rank-resets">' + formatNum(g.score) + "</span></td>" +
          '<td class="num">' + formatNum(g.totalResets) + "</td>" +
          '<td class="num">' + formatNum(g.memberCount) + "</td>" +
          '<td class="num">' + formatNum(g.avgLevel) + "</td>" +
        "</tr>"
      );
    }).join("");
  }

  async function loadRanking(showSpinner) {
    const reqId = ++rankingRequestSeq;
    showBoxFeedback(rankingFeedback, "", "");
    const isGuilds = rankingTab === "guilds";
    const targetBody = isGuilds ? rankingGuildTableBody : rankingTableBody;

    if (showSpinner) {
      targetBody.innerHTML =
        '<tr><td colspan="7" class="ranking-empty">' +
        (isGuilds ? "Carregando ranking de guildas..." : "Carregando ranking...") +
        "</td></tr>";
    }
    refreshRankingBtn.disabled = true;

    try {
      let url = "";
      if (isGuilds) {
        const qs = new URLSearchParams({ sort: rankingGuildSort, limit: "50" });
        if (rankingGuildQuery) qs.set("q", rankingGuildQuery);
        url = API_BASE + "/ranking/guilds?" + qs.toString();
      } else {
        const qs = new URLSearchParams({ classGroup: rankingClass, sort: rankingSort, limit: "50" });
        if (rankingCharQuery) qs.set("q", rankingCharQuery);
        url = API_BASE + "/ranking?" + qs.toString();
      }

      const res = await fetch(url, {
        method: "GET",
        headers: { "Accept": "application/json" },
        cache: "no-store"
      });
      const data = await res.json().catch(() => ({}));
      if (reqId !== rankingRequestSeq) return;
      if (!res.ok || !data.ok) {
        throw new Error(data.message || "Não foi possível carregar o ranking agora.");
      }
      if (isGuilds) {
        renderGuildRanking(data);
      } else {
        renderCharacterRanking(data);
      }
    } catch (err) {
      if (reqId !== rankingRequestSeq) return;
      rankingUpdatedText.textContent = "Indisponível no momento";
      targetBody.innerHTML =
        '<tr><td colspan="7" class="ranking-empty">Não foi possível carregar o ranking agora.</td></tr>';
      showBoxFeedback(rankingFeedback, "error", (err && err.message) || "Erro ao consultar o ranking.");
    } finally {
      if (reqId === rankingRequestSeq) {
        refreshRankingBtn.disabled = false;
      }
    }
  }

  function setRankingTab(nextTab, opts) {
    const isGuilds = nextTab === "guilds";
    rankingTab = isGuilds ? "guilds" : "characters";

    rankingTabChars.classList.toggle("active", !isGuilds);
    rankingTabChars.setAttribute("aria-selected", String(!isGuilds));
    rankingTabGuilds.classList.toggle("active", isGuilds);
    rankingTabGuilds.setAttribute("aria-selected", String(isGuilds));

    rankingCharControls.classList.toggle("hidden", isGuilds);
    rankingGuildControls.classList.toggle("hidden", !isGuilds);
    rankingCharTableWrap.classList.toggle("hidden", isGuilds);
    rankingGuildTableWrap.classList.toggle("hidden", !isGuilds);

    rankingSearchInput.placeholder = isGuilds ? "Buscar guilda ou mestre..." : "Buscar personagem...";
    rankingSearchInput.value = isGuilds ? rankingGuildQuery : rankingCharQuery;
    updateSearchClearButton();

    if (!opts || opts.load !== false) {
      loadRanking(true);
    }
  }

  rankingTabChars.addEventListener("click", () => {
    if (rankingTab !== "characters") setRankingTab("characters");
  });

  rankingTabGuilds.addEventListener("click", () => {
    if (rankingTab !== "guilds") setRankingTab("guilds");
  });

  rankingClassFilters.querySelectorAll("[data-class]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const next = btn.dataset.class || "all";
      if (next === rankingClass) return;
      rankingClass = next;
      rankingClassFilters.querySelectorAll("[data-class]").forEach((b) => {
        b.classList.toggle("active", b === btn);
      });
      loadRanking(true);
    });
  });

  rankingSortGroup.querySelectorAll("[data-sort]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const next = btn.dataset.sort || "resets";
      if (next === rankingSort) return;
      rankingSort = next;
      rankingSortGroup.querySelectorAll("[data-sort]").forEach((b) => {
        b.classList.toggle("active", b === btn);
      });
      loadRanking(true);
    });
  });

  rankingGuildSortGroup.querySelectorAll("[data-guild-sort]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const next = btn.dataset.guildSort || "score";
      if (next === rankingGuildSort) return;
      rankingGuildSort = next;
      rankingGuildSortGroup.querySelectorAll("[data-guild-sort]").forEach((b) => {
        b.classList.toggle("active", b === btn);
      });
      loadRanking(true);
    });
  });

  function applySearchInput(immediate) {
    const val = rankingSearchInput.value.trim();
    if (rankingTab === "guilds") {
      rankingGuildQuery = val;
    } else {
      rankingCharQuery = val;
    }
    updateSearchClearButton();

    if (rankingSearchTimer) {
      clearTimeout(rankingSearchTimer);
      rankingSearchTimer = null;
    }
    if (immediate) {
      loadRanking(true);
    } else {
      rankingSearchTimer = setTimeout(() => {
        rankingSearchTimer = null;
        loadRanking(false);
      }, 260);
    }
  }

  rankingSearchInput.addEventListener("input", () => applySearchInput(false));
  rankingSearchInput.addEventListener("keydown", (e) => {
    if (e.key === "Enter") {
      e.preventDefault();
      applySearchInput(true);
    } else if (e.key === "Escape" && rankingSearchInput.value) {
      e.preventDefault();
      rankingSearchInput.value = "";
      applySearchInput(true);
    }
  });

  rankingSearchClear.addEventListener("click", () => {
    rankingSearchInput.value = "";
    applySearchInput(true);
    rankingSearchInput.focus();
  });

  rankingTableBody.addEventListener("click", (e) => {
    const btn = e.target.closest("[data-jump-guild]");
    if (!btn) return;
    const gName = btn.getAttribute("data-jump-guild") || "";
    if (!gName) return;
    rankingGuildQuery = gName;
    setRankingTab("guilds");
  });

  refreshRankingBtn.addEventListener("click", () => loadRanking(false));

  // ==================== INIT ====================
  applyOsDownloadHighlight();
  setupCopyButtons();
  loadLauncherManifest();
  // Evita flash dos botões Entrar/Criar Conta se já houver sessão salva
  try {
    if (localStorage.getItem(TOKEN_KEY)) {
      updateAuthVisibility(true, "Conta");
    }
  } catch (_) {}
  applyRoute(resolveRouteFromHash(), { scroll: false });
  loadCurrentSession(true);
})();
