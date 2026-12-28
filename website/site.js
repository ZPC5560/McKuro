/* McKuro site v2: progressive enhancement only.
   With JS off every panel is still readable (no-JS shows the first panel and all tab labels).
   Motion is capped by prefers-reduced-motion. */
(function () {
  "use strict";

  var reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  var $ = function (s, r) { return (r || document).querySelector(s); };
  var $$ = function (s, r) { return Array.prototype.slice.call((r || document).querySelectorAll(s)); };

  /* ---------- 1. nav: stuck state + mobile drawer ---------- */
  var nav = $("#nav"), burger = $("#burger"), drawer = $("#drawer");

  /* Hide-on-scroll-down, reveal-on-scroll-up. Only meaningful while the burger nav is
     active (the CSS gates it to <=900px), but the class is harmless on desktop.
     The last few pixels of scroll-down are ignored so a stray wheel tick or the
     rubber-band at the top of a touch scroll cannot flap the bar. */
  var lastY = window.scrollY || 0, navTick = false;
  function onNavScroll() {
    var y = Math.max(window.scrollY || 0, 0);
    var dy = y - lastY;
    if (Math.abs(dy) < 6) { return; }
    var open = burger && burger.getAttribute("aria-expanded") === "true";
    if (open) { nav.classList.remove("is-hidden"); }
    else if (dy > 0 && y > 140) { nav.classList.add("is-hidden"); }
    else if (dy < 0) { nav.classList.remove("is-hidden"); }
    lastY = y;
  }
  if (nav) {
    var onScroll = function () {
      nav.classList.toggle("is-stuck", window.scrollY > 8);
      if (!navTick) {
        navTick = true;
        requestAnimationFrame(function () { navTick = false; onNavScroll(); });
      }
    };
    onScroll();
    window.addEventListener("scroll", onScroll, { passive: true });
  }
  if (burger && drawer) {
    var setDrawer = function (open) {
      burger.setAttribute("aria-expanded", String(open));
      burger.setAttribute("aria-label", open ? "关闭菜单" : "打开菜单");
      if (open) { drawer.removeAttribute("hidden"); } else { drawer.setAttribute("hidden", ""); }
      /* An open menu must never be off screen. */
      if (open && nav) { nav.classList.remove("is-hidden"); }
    };
    burger.addEventListener("click", function () { setDrawer(burger.getAttribute("aria-expanded") !== "true"); });
    drawer.addEventListener("click", function (e) { if (e.target.tagName === "A") { setDrawer(false); } });
    window.addEventListener("keydown", function (e) {
      if (e.key === "Escape" && burger.getAttribute("aria-expanded") === "true") { setDrawer(false); burger.focus(); }
    });
    window.matchMedia("(min-width: 901px)").addEventListener("change", function (e) { if (e.matches) { setDrawer(false); } });
    /* Tapping outside closes it: on a phone the drawer covers most of the screen and
       the burger is the only obvious way back. */
    document.addEventListener("pointerdown", function (e) {
      if (burger.getAttribute("aria-expanded") !== "true") { return; }
      if (drawer.contains(e.target) || burger.contains(e.target)) { return; }
      setDrawer(false);
    }, { passive: true });
  }

  /* A reload can restore the scroll position without reopening the FAQ. */
  function showTokenGuide() {
    if (location.hash !== "#token-login") { return; }
    var guide = $("#token-login");
    guide.closest("details").open = true;
    requestAnimationFrame(function () { guide.scrollIntoView({ behavior: "instant" }); });
  }
  window.addEventListener("pageshow", showTokenGuide);
  window.addEventListener("hashchange", showTokenGuide);

  /* ---------- 1b. hero promotional reel (4-act product showcase) ----------
     Cycles smoothly through 4 signature workflows inside the hero window.
     Respects prefers-reduced-motion (stays on act 1, still clickable), pauses on
     hover/focus, off-screen (IntersectionObserver), or hidden tab, and drives the
     bottom timeline progress fill purely on the compositor thread. */
  var promo = $("[data-promo]");
  if (promo) {
    var pScenes = $$(".pscene", promo);
    var pSegs = $$(".promo__seg", promo);
    var pRailBtns = $$(".promo__rail-btn", promo);
    var pRail = $("[data-promo-rail]", promo);
    var pStatus = $("[data-promo-status] span:last-child", promo);
    var pToggle = $("[data-promo-toggle]", promo);
    var pClock = $("[data-promo-clock]", promo);
    var PROMO_DUR = 4200;
    var pIdx = 0;
    var pRemaining = PROMO_DUR;
    var pStartedAt = 0;
    var pTimer = 0;
    var pUserPaused = reduce;
    var pHoverPaused = false;
    var pInView = true;
    var pClockSec = 5 * 3600 + 35 * 60 + 48;

    var isPromoPaused = function () {
      return pUserPaused || pHoverPaused || !pInView || document.hidden;
    };

    var syncPromoPause = function () {
      var paused = isPromoPaused();
      promo.setAttribute("data-paused", paused ? "true" : "false");
      promo.setAttribute("data-user-paused", pUserPaused ? "true" : "false");
      if (pToggle) {
        pToggle.setAttribute("aria-pressed", String(pUserPaused));
        pToggle.setAttribute("aria-label", pUserPaused ? "继续播放宣传动画" : "暂停宣传动画");
      }
      if (paused) {
        if (pTimer) {
          clearTimeout(pTimer);
          pTimer = 0;
          pRemaining = Math.max(200, pRemaining - (performance.now() - pStartedAt));
        }
      } else if (!pTimer && pScenes.length > 1) {
        pStartedAt = performance.now();
        pTimer = window.setTimeout(function () {
          pTimer = 0;
          showPromoScene((pIdx + 1) % pScenes.length);
        }, pRemaining);
      }
    };

    var showPromoScene = function (next) {
      pIdx = ((next % pScenes.length) + pScenes.length) % pScenes.length;
      if (pTimer) { clearTimeout(pTimer); pTimer = 0; }
      pRemaining = PROMO_DUR;
      if (pRail) { pRail.style.setProperty("--active", String(pIdx)); }
      pScenes.forEach(function (sc, i) {
        var on = i === pIdx;
        sc.classList.toggle("is-on", on);
        if (on && pStatus) { pStatus.textContent = sc.getAttribute("data-label") || ""; }
      });
      pRailBtns.forEach(function (b, i) { b.classList.toggle("is-on", i === pIdx); });
      pSegs.forEach(function (seg, i) {
        var on = i === pIdx;
        seg.classList.remove("is-on");
        seg.classList.toggle("is-done", i < pIdx);
        seg.setAttribute("aria-selected", String(on));
        if (on) {
          void seg.offsetWidth; // restart progress bar cleanly from 0
          seg.classList.add("is-on");
        }
      });
      syncPromoPause();
    };

    $$("[data-promo-go]", promo).forEach(function (btn) {
      btn.addEventListener("click", function () {
        var target = parseInt(btn.getAttribute("data-promo-go"), 10);
        if (!isNaN(target)) { showPromoScene(target); }
      });
    });

    if (pToggle) {
      pToggle.addEventListener("click", function () {
        pUserPaused = !pUserPaused;
        syncPromoPause();
      });
    }

    promo.addEventListener("pointerenter", function () { pHoverPaused = true; syncPromoPause(); });
    promo.addEventListener("pointerleave", function () { pHoverPaused = false; syncPromoPause(); });
    promo.addEventListener("focusin", function () { pHoverPaused = true; syncPromoPause(); });
    promo.addEventListener("focusout", function (e) {
      if (!promo.contains(e.relatedTarget)) { pHoverPaused = false; syncPromoPause(); }
    });

    if ("IntersectionObserver" in window) {
      new IntersectionObserver(function (en) {
        pInView = en[0].isIntersecting;
        syncPromoPause();
      }, { threshold: 0.1 }).observe(promo);
    }
    document.addEventListener("visibilitychange", syncPromoPause);

    /* Tick the Act 2 stamina countdown once per second only while visible & running */
    if (pClock && !reduce) {
      window.setInterval(function () {
        if (!pInView || document.hidden || pIdx !== 1) { return; }
        pClockSec = pClockSec > 1 ? pClockSec - 1 : 5 * 3600 + 35 * 60 + 48;
        var h = String(Math.floor(pClockSec / 3600)).padStart(2, "0");
        var m = String(Math.floor((pClockSec % 3600) / 60)).padStart(2, "0");
        var s = String(pClockSec % 60).padStart(2, "0");
        pClock.textContent = h + ":" + m + ":" + s + " 后满";
      }, 1000);
    }

    showPromoScene(0);
  }

  /* ---------- 2. reveal on scroll ----------
     Deliberately narrow. A landing page that animates every section turns reading
     into waiting, and each extra reveal devalues the next one. The moments kept:
       - each section's heading block (once, on arrival)
       - the module grid and the step list (their only entrance)
       - the download card (the page's final call to action)
     Cards inside a grid get a small stagger so the group reads as one gesture
     rather than five independent fades.

     Everything else is simply there. The un-animated state is visible: `.reveal`
     is added by this script in the same tick it starts observing, so a failed
     script or a browser without IntersectionObserver shows the page, not a blank. */
  if (!reduce && "IntersectionObserver" in window) {
    var io = new IntersectionObserver(function (entries) {
      entries.forEach(function (en) {
        if (!en.isIntersecting) { return; }
        en.target.classList.add("is-in");
        io.unobserve(en.target);            // reveal once; never replay on scroll-up
      });
    }, { rootMargin: "0px 0px -12% 0px", threshold: 0.06 });

    var groups = { ".mods": 60, ".steps": 70, ".looks": 60 };
    Object.keys(groups).forEach(function (sel) {
      var g = $(sel);
      if (!g) { return; }
      Array.prototype.forEach.call(g.children, function (c, i) {
        c.style.setProperty("--d", Math.min(i, 6) * groups[sel] + "ms");
      });
    });

    $$(".sec__head").forEach(function (h) {
      h.classList.add("reveal", "reveal--lead");
      io.observe(h);
    });
    $$(".mod, .steps li, .looks li, .dl__card, .stage").forEach(function (el) {
      el.classList.add("reveal");
      io.observe(el);
    });
  }

  /* ---------- 3. sign-in calendar: mark done days from --done ---------- */
  $$(".cal").forEach(function (cal) {
    var done = parseInt(getComputedStyle(cal).getPropertyValue("--done"), 10) || 0;
    $$("span", cal).forEach(function (d, i) {
      if (i < done - 1) { d.classList.add("done"); }
      else if (i === done - 1) { d.classList.add("today"); }
    });
  });

  /* ---------- 3b. INTAKE: scrolling folds the data cards into the window ----------
     Progress is read from the sticky stage's own position (no scroll listener maths
     beyond a rAF throttle). Each card flies to its slot, then the card content fades
     as the slot lights up, so the window appears to swallow the data. */
  var intake = $("[data-intake]");
  if (intake) {
    // progress must be measured on the tall SECTION, not the sticky child:
    // a pinned element keeps a constant top and would never advance.
    var intakeSec = intake.closest(".intake") || intake.parentElement;
    var cards = $$(".dcard", intake);
    var slotBox = $("[data-slots]", intake);
    var win = $(".intake__win", intake);

    // Desks come from the markup, but the landing slots are generated: the count must
    // match the number of cards, and markup would silently drift out of sync.
    if (slotBox && slotBox.children.length !== cards.length) {
      slotBox.textContent = "";
      cards.forEach(function () { slotBox.appendChild(document.createElement("i")); });
    }
    var slots = slotBox ? $$("i", slotBox) : [];

    // give each card a target: centre of its slot inside the window
    function layout() {
      if (!win || !slots.length) { return; }
      slots.forEach(function (s, i) {
        var card = cards[i];
        if (!card) { return; }
        var sr = s.getBoundingClientRect();
        var cr = card.getBoundingClientRect();
        if (!cr.width || !sr.width) { return; }
        card.style.setProperty("--tx", (sr.left + sr.width / 2 - (cr.left + cr.width / 2)).toFixed(1) + "px");
        card.style.setProperty("--ty", (sr.top + sr.height / 2 - (cr.top + cr.height / 2)).toFixed(1) + "px");
        card.style.setProperty("--sc", (sr.width / cr.width).toFixed(3));
      });
    }

    var ticking = false;
    function paint() {
      ticking = false;
      var r = intakeSec.getBoundingClientRect();
      // 0 when the section top reaches the sticky offset, 1 at the end of the travel
      var pinned = parseFloat(getComputedStyle(intake).top) || 96;
      var travel = Math.max(r.height - intake.offsetHeight, 1);
      var p = Math.min(Math.max((pinned - r.top) / travel, 0), 1);
      p = p < 0.5 ? 2 * p * p : 1 - Math.pow(-2 * p + 2, 2) / 2; // easeInOutQuad

      // The window reaches full size early, but its CONTENTS wait until the cards are
      // basically home (0.82). Fading it open at 0.22 showed an empty shell with a
      // title bar while the cards were still in flight, which read as a cut rather than
      // as the cards filling it.
      var shell = Math.min(p / 0.22, 1);
      var filled = Math.min(Math.max((p - 0.82) / 0.18, 0), 1);
      if (win) {
        win.style.opacity = String(shell);
        win.style.transform = "translate(-50%, -50%) scale(" + (0.9 + 0.1 * shell).toFixed(4) + ")";
      }
      // data-filled drives the title bar + slot grid fade (see 11-intake.css)
      if (filled > 0.5) { intake.setAttribute("data-filled", ""); } else { intake.removeAttribute("data-filled"); }

      cards.forEach(function (c, i) {
        var start = i * 0.06;
        var cp = Math.min(Math.max((p - start) / (1 - start), 0), 1);
        var e = cp < 0.5 ? 2 * cp * cp : 1 - Math.pow(-2 * cp + 2, 2) / 2;
        c.style.transform =
          "translate(calc(var(--tx) * " + e.toFixed(4) + "), calc(var(--ty) * " + e.toFixed(4) + ")) " +
          "scale(" + (1 + (parseFloat(c.style.getPropertyValue("--sc") || 1) - 1) * e).toFixed(4) + ")";
        // the cards stay visible: they become the window's "今日数据" grid
        c.style.opacity = "1";
        var s = slots[i];
        if (s) { s.classList.toggle("is-lit", e > 0.88); }
      });
      if (p > 0.98) { intake.setAttribute("data-done", ""); } else { intake.removeAttribute("data-done"); }
    }
    function onScroll() { if (!ticking) { ticking = true; requestAnimationFrame(paint); } }

    if (reduce) {
      /* No staging at all: the section degrades to the five cards as a plain grid
         (11-intake.css). The cards must NOT be hidden here — the empty window they
         would leave behind is exactly the blank panel this branch is supposed to
         avoid. The window itself is decorative once nothing travels into it. */
      if (win) { win.style.display = "none"; }
      intake.setAttribute("data-filled", "");
      intake.setAttribute("data-done", "");
    } else {
      layout();
      window.addEventListener("resize", function () { layout(); paint(); });
      window.addEventListener("scroll", onScroll, { passive: true });
      /* The first measurement can land before the web fonts have swapped, which changes
         every card's height and therefore every target offset. Re-measure once the
         fonts are ready and once the hero staged its first paint. */
      if (document.fonts && document.fonts.ready) {
        document.fonts.ready.then(function () { layout(); paint(); });
      }
      paint();
    }
  }

  /* ---------- 4. SIGNATURE demo: only automatic turns simulate syncing ---------- */
  var app = $("[data-demo]");
  var tabs = $$(".tab");
  var status = $("[data-demo-status]");
  var pulse = $("[data-demo-status-pulse]");
  var current = 0, timer = null, pending = null;

  function setStatus(syncing) {
    if (!app) { return; }
    app.classList.toggle("is-syncing", syncing);
    if (status) { status.textContent = syncing ? "同步中…" : "同步"; }
    if (pulse) { pulse.hidden = !syncing; }
  }

  function select(idx, focus, automatic) {
    if (!tabs.length) { return; }
    idx = (idx + tabs.length) % tabs.length;
    var tab = tabs[idx];
    var key = tab.getAttribute("data-tab");
    tabs.forEach(function (t, i) {
      var on = i === idx;
      t.classList.toggle("is-on", on);
      t.setAttribute("aria-selected", String(on));
      t.tabIndex = on ? 0 : -1;
    });
    if (focus) { tab.focus(); }
    $$(".app__rail li[data-rail-for]").forEach(function (li) {
      li.classList.toggle("is-on", li.getAttribute("data-rail-for") === key);
    });
    clearTimeout(pending);
    pending = null;
    if (!$("#p-" + key).hidden) { current = idx; setStatus(false); return; }
    var show = function () {
      pending = null;
      current = idx;
      $$(".panel").forEach(function (p) {
        var on = p.id === "p-" + key;
        p.hidden = !on;
        p.classList.toggle("is-on", on);
        p.classList.remove("is-enter");
        if (on && !reduce) { void p.offsetWidth; p.classList.add("is-enter"); }
      });
      setStatus(false);
    };
    if (reduce || !automatic) { show(); return; }
    setStatus(true);
    pending = setTimeout(show, 420);
  }

  if (tabs.length) {
    tabs.forEach(function (t, i) {
      t.addEventListener("click", function () { stopAuto(); select(i); });
      t.addEventListener("keydown", function (e) {
        var k = e.key, n = null;
        if (k === "ArrowRight" || k === "ArrowDown") { n = current + 1; }
        else if (k === "ArrowLeft" || k === "ArrowUp") { n = current - 1; }
        else if (k === "Home") { n = 0; }
        else if (k === "End") { n = tabs.length - 1; }
        if (n === null) { return; }
        e.preventDefault(); stopAuto(); select(n, true);
      });
    });
    // hero shortcuts jump straight to a panel
    $$("[data-goto]").forEach(function (a) {
      a.addEventListener("click", function () {
        var key = a.getAttribute("data-goto");
        var i = tabs.findIndex(function (t) { return t.getAttribute("data-tab") === key; });
        if (i >= 0) { stopAuto(); select(i); }
      });
    });
    select(0);
  }

  // gentle auto-advance only while the stage is on screen; any interaction stops it for good
  var userTook = false;
  function startAuto() {
    if (reduce || timer || userTook || !tabs.length) { return; }
    timer = setInterval(function () { select(current + 1, false, true); }, 5200);
  }
  function stopAuto() { userTook = true; if (timer) { clearInterval(timer); timer = null; } }
  function pauseAuto() { if (timer) { clearInterval(timer); timer = null; } }
  var stage = $(".stage");
  if (stage && "IntersectionObserver" in window) {
    new IntersectionObserver(function (en) { if (en[0].isIntersecting) { startAuto(); } else { pauseAuto(); } }, { threshold: 0.35 }).observe(stage);
    stage.addEventListener("mouseenter", pauseAuto);
    stage.addEventListener("mouseleave", startAuto);
    stage.addEventListener("focusin", pauseAuto);
  }
  document.addEventListener("visibilitychange", function () { if (document.hidden) { pauseAuto(); } });

  /* ---------- 5. curved wall: scroll turns the ring a few degrees ---------- */
  var ring = $("[data-wall]");
  if (ring && !reduce) {
    var ticking = false;
    var turn = function () {
      ticking = false;
      var r = ring.getBoundingClientRect();
      var p = (r.top + r.height / 2 - window.innerHeight / 2) / window.innerHeight; // -1..1
      p = Math.max(-1, Math.min(1, p));
      ring.style.transform = "rotateY(" + (p * -9).toFixed(2) + "deg)";
    };
    window.addEventListener("scroll", function () { if (!ticking) { ticking = true; requestAnimationFrame(turn); } }, { passive: true });
    turn();
  }
  /* ---------- 6. version rail + OS-aware download selection ----------
     The version/date and every download link are baked at build time from
     CHANGELOG.md (build.py), so this script never builds URLs. It only:
       - types the rail in (the one entrance animation left on this page), and
       - detects the visitor's OS, marks the matching platform card and points
         the top CTA (hero + download section) at that card's primary asset.
     No-JS visitors see all four cards with direct links, so nothing depends on
     this block running. */
  var state = { version: "", date: "", typed: false };
  var railV = $('[data-rail="version"]'), railD = $('[data-rail="date"]');
  if (railV) { state.version = railV.textContent.trim(); }
  if (railD) { state.date = railD.textContent.trim(); }

  function setVersionText(ver, date) {
    if (ver) { state.version = ver; }
    if (date) { state.date = date; }
    $$('[data-rail="version"]').forEach(function (el) { el.removeAttribute("data-typing"); el.textContent = state.version; });
    $$('[data-rail="date"]').forEach(function (el) { el.removeAttribute("data-typing"); el.textContent = state.date; });
  }
  function typeInto(el, text, done) {
    var i = 0;
    el.textContent = "";
    el.setAttribute("data-typing", "");
    var tick = function () {
      if (!el.hasAttribute("data-typing")) { return; } // a live value replaced it mid-way
      i += 1;
      el.textContent = text.slice(0, i);
      if (i < text.length) { setTimeout(tick, 34); }
      else { el.removeAttribute("data-typing"); if (done) { done(); } }
    };
    setTimeout(tick, 600);
  }
  if (!reduce && railV && railD) {
    typeInto(railV, state.version, function () { typeInto(railD, state.date, null); });
  }

  /* --- OS detection ---
     Windows/Linux ship x64 builds only. macOS: arm64 by default (Apple Silicon
     is the common case and the UA keeps "Intel Mac OS X" there for Safari and
     Firefox), corrected to x64 via the high-entropy hint when the browser offers
     it. Both macOS cards stay visible anyway, so a wrong guess never hides the
     other build. */
  var PLATFORM_NAME = { windows: "Windows", macos: "macOS", linux: "Linux", ios: "iOS", android: "Android" };
  function detectOS() {
    var ua = navigator.userAgent || "";
    if (/iPhone|iPad|iPod/i.test(ua)) { return { os: "ios", arch: "" }; }
    if (/Android/i.test(ua)) { return { os: "android", arch: "" }; }
    if (/Mac/i.test(ua)) { return { os: "macos", arch: "arm64" }; }
    if (/Windows|Win32|Win64/i.test(ua)) { return { os: "windows", arch: "x64" }; }
    if (/CrOS|Linux|X11/i.test(ua)) { return { os: "linux", arch: "x64" }; }
    return { os: "unknown", arch: "" };
  }
  function platformCard(os, arch) {
    if (os === "macos") { return $('[data-os="macos"][data-arch="' + arch + '"]'); }
    if (os === "windows" || os === "linux") { return $('[data-os="' + os + '"]'); }
    return null;
  }
  function archLabel(arch) { return arch === "arm64" ? "Apple 芯片" : "Intel"; }
  function applyOS(os, arch) {
    var card = platformCard(os, arch);
    var primary = card ? $(".btn--primary", card) : null;
    var name = PLATFORM_NAME[os] || "";
    var label = os === "macos" ? name + "（" + archLabel(arch) + "）" : name + " x64";

    if (card) {
      card.classList.add("is-match");
      var reco = $("[data-reco]", card);
      if (reco) { reco.removeAttribute("hidden"); }
    }
    $$("[data-dl-primary]").forEach(function (a) {
      if (primary) {
        a.href = primary.href;
        a.setAttribute("aria-label", "下载 McKuro · " + label);
      }
    });
    var osLine = $("[data-dl-os]");
    if (osLine) {
      osLine.innerHTML = (os === "unknown" || !name)
        ? "未识别到你的系统；下方列出了全部平台的安装包，按需选择即可。"
        : "已为你选择 <b>" + label + "</b> 的安装包。";
    }
  }

  var detected = detectOS();
  applyOS(detected.os, detected.arch);
  if (detected.os === "macos" && navigator.userAgentData && navigator.userAgentData.getHighEntropyValues) {
    navigator.userAgentData.getHighEntropyValues(["architecture"]).then(function (h) {
      var arch = (h && h.architecture === "x86") ? "x64" : "arm64";
      if (arch !== detected.arch) { applyOS("macos", arch); }
    }).catch(function () { /* no hint: keep the tentative arm64 pick */ });
  }

  /* ---------- 7. count-up numbers (real values only) ---------- */
  var counters = $$("[data-count]");
  if (!reduce && counters.length && "IntersectionObserver" in window) {
    var cio = new IntersectionObserver(function (entries) {
      entries.forEach(function (en) {
        if (!en.isIntersecting) { return; }
        var el = en.target, target = parseInt(el.getAttribute("data-count"), 10), t0 = performance.now();
        cio.unobserve(el);
        var step = function (now) {
          var t = Math.min((now - t0) / 900, 1);
          el.textContent = String(Math.round(target * (1 - Math.pow(1 - t, 3))));
          if (t < 1) { requestAnimationFrame(step); }
        };
        requestAnimationFrame(step);
      });
    }, { threshold: 0.5 });
    counters.forEach(function (el) { cio.observe(el); });
  }
  /* ---------- 8. CHANGELOG language switch (中文 / English) ----------
     Only the release notes are bilingual: CHANGELOG.md carries a Chinese body and an
     English body per release, and build.py renders both into the same markup
     (tools/changelog.py to_html(with_en=True)). Unreleased history has Chinese only,
     so a release without a translation keeps its Chinese body even in English mode —
     the alternative (blank entries) would look like a rendering bug.

     The choice is remembered, because someone who reads the log in English will come
     back to it. A stored value is the only way the page starts in English; without one
     we never override the browser, since the page itself is written in Chinese. */
  var clList = $("#changelog-list");
  var langBox = $("#cl-lang");
  /* No translation anywhere yet (every release predates the bilingual policy) means the
     switch would flip between two identical renderings — leave it out entirely. */
  if (clList && langBox && $(".cl[data-has-en]", clList)) {
    var LANG_KEY = "mckuro.clang";

    var applyLang = function (lang) {
      var en = lang === "en";
      clList.setAttribute("data-cl-lang", en ? "en" : "zh");
      $$(".lang__btn", langBox).forEach(function (b) {
        var on = b.getAttribute("data-lang") === (en ? "en" : "zh");
        b.classList.toggle("is-on", on);
        b.setAttribute("aria-pressed", String(on));
      });
      /* In English mode a translated release shows its English body directly, so the
         per-entry <details> must be OPEN — a <details> that is closed keeps its body
         hidden whatever `display` it is given, and this is the one place that would
         otherwise render an empty card. It is closed again in Chinese mode so the
         "one toggle at a time" rule holds and the entries stay compact. */
      $$(".cl__en", clList).forEach(function (d) { d.open = en; });
    };

    var stored = null;
    try { stored = window.localStorage.getItem(LANG_KEY); } catch (e) { /* private mode */ }
    if (stored !== "en" && stored !== "zh") { stored = "zh"; }
    /* Coming back to the page in English is only worth honouring if the newest release
       actually has English; a stale "en" from an older visit should not open the log on
       a language that no longer has anything to show. */
    if (stored === "en" && !$(".cl[data-has-en]", clList)) { stored = "zh"; }
    applyLang(stored);
    langBox.removeAttribute("hidden");

    $$(".lang__btn", langBox).forEach(function (b) {
      b.addEventListener("click", function () {
        var lang = b.getAttribute("data-lang") === "en" ? "en" : "zh";
        applyLang(lang);
        try { window.localStorage.setItem(LANG_KEY, lang); } catch (e) { /* quota / private */ }
      });
    });
  }

  /* ---------- 8b. CHANGELOG version nav (multi-level tree) ----------
     The tree itself is static markup (build.py -> changelog_nav()): major.minor
     groups, optional patch subheadings, version links. Without JS a link is a
     plain in-page jump to the entry's summary. With JS, clicking also opens the
     <details> so the release's body is visible on arrival, and the chip under
     the reading position stays highlighted — opening its group if it was
     collapsed, so the highlight never points at a hidden entry. */
  var clNav = $(".clnav");
  if (clNav) {
    var clChips = $$(".clnav__link, .clnav__sublink", clNav);
    clNav.addEventListener("click", function (e) {
      var a = e.target.closest ? e.target.closest("a") : null;
      if (!a || !a.getAttribute("href")) { return; }
      var el = document.getElementById(a.getAttribute("href").slice(1));
      if (el) { el.open = true; }
    });
    var clEntries = $("#changelog-list") ? $$(".cl", $("#changelog-list")) : [];
    if (clChips.length > 1 && clEntries.length && "IntersectionObserver" in window) {
      var chipById = {};
      clChips.forEach(function (c) { chipById[c.getAttribute("href").slice(1)] = c; });
      var clIO = new IntersectionObserver(function (entries) {
        entries.forEach(function (en) {
          var chip = chipById[en.target.id];
          if (!chip) { return; }
          if (en.isIntersecting) {
            clChips.forEach(function (c) { c.classList.remove("is-here"); });
            chip.classList.add("is-here");
            var grp = chip.closest ? chip.closest(".clnav__grp") : null;
            if (grp && !grp.open) { grp.open = true; }
          }
        });
      }, { rootMargin: "-20% 0px -55% 0px", threshold: 0 });
      clEntries.forEach(function (el) { clIO.observe(el); });
    }
  }
})();
