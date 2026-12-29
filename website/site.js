(() => {
  "use strict";
  const $ = (selector, root = document) => root.querySelector(selector);
  const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
  document.documentElement.classList.add("js");

  const menu = $(".menu");
  const links = $("#links");
  menu.hidden = false;
  function setMenu(open) {
    menu.setAttribute("aria-expanded", String(open));
    links.classList.toggle("open", open);
  }
  menu.addEventListener("click", () => setMenu(!links.classList.contains("open")));
  document.addEventListener("focusin", event => {
    if (event.target !== menu && !links.contains(event.target)) setMenu(false);
  });
  document.addEventListener("click", event => {
    if (!menu.contains(event.target)) setMenu(false);
  });
  document.addEventListener("keydown", event => {
    if (event.key === "Escape" && links.classList.contains("open")) {
      setMenu(false);
      menu.focus();
    }
  });
  const log = $("#changelog-list");
  if (log) {
    initChangelog(log);
    return;
  }

  const sections = $$('a[href^="#"]', links);
  function markSection() {
    let current = sections[0];
    for (const link of sections.slice(1)) {
      if ($(link.hash).getBoundingClientRect().top <= 155) current = link;
    }
    if (current.hasAttribute("aria-current")) return;
    $("a[aria-current]", links).removeAttribute("aria-current");
    current.setAttribute("aria-current", "location");
  }
  window.addEventListener("scroll", markSection, { passive: true });

  const previews = $$(".example");
  function selectGame(hash) {
    for (const panel of previews) panel.hidden = "#" + panel.id !== hash;
    for (const link of $$(".switch a")) {
      if (link.hash === hash) link.setAttribute("aria-current", "true");
      else link.removeAttribute("aria-current");
    }
  }
  function navigate() {
    const id = location.hash.slice(1);
    if (id === "changelog" || id.startsWith("rel-")) {
      location.replace("changelog.html" + (id === "changelog" ? "" : location.hash));
      return;
    }
    if (id === "waves" || id === "punish") {
      selectGame(location.hash);
      $("#demo").scrollIntoView();
    } else if (id === "token-login") {
      const detail = $("#token-login").closest("details");
      detail.open = true;
      detail.scrollIntoView();
    }
    markSection();
  }
  selectGame("#waves");
  window.addEventListener("hashchange", navigate);
  window.addEventListener("pageshow", navigate);
  for (const link of $$(".poster, .switch a, a[href='#token-login']")) {
    link.addEventListener("click", event => {
      if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
      event.preventDefault();
      if (location.hash !== link.hash) history.pushState(null, "", link.hash);
      if (link.closest(".switch")) selectGame(link.hash);
      else navigate();
    });
  }

  // Do not guess a Mac's architecture or recommend Linux builds to Android visitors.
  const ua = navigator.userAgent;
  if (!/Android|iPad|iPhone|CrOS|Mobile/i.test(ua)) {
    if (/Windows/.test(ua)) $("#dl-windows").classList.add("is-match");
    if (/Linux x86_64/.test(ua)) $("#dl-linux").classList.add("is-match");
    if (/Macintosh/.test(ua) && navigator.maxTouchPoints < 2) {
      for (const mac of $$('[data-os="macos"]')) mac.classList.add("is-match");
    }
    for (const badge of $$(".is-match [data-reco]")) badge.hidden = false;
  }

  const film = $("#film");
  const video = $("video", film);
  const watch = $("#watch");
  watch.addEventListener("click", event => {
    if (!film.showModal || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    if (!video.src) {
      video.poster = "assets/intro-cover.webp";
      video.src = watch.href;
    }
    film.showModal();
    video.play().catch(error => {
      // Native controls remain available if the browser blocks playback.
      if (error.name !== "NotAllowedError" && error.name !== "AbortError") console.error(error);
    });
  });
  async function closeFilm(event) {
    event.preventDefault();
    if (film.classList.contains("is-closing")) return;
    video.pause();
    film.classList.add("is-closing");
    await Promise.allSettled(film.getAnimations().map(animation => animation.finished));
    film.close();
    film.classList.remove("is-closing");
  }
  $("button", film).addEventListener("click", closeFilm);
  film.addEventListener("cancel", closeFilm);
  film.addEventListener("click", event => {
    if (event.target === film) closeFilm(event);
  });
  film.addEventListener("close", () => {
    if (film.open) return;
    video.pause();
    video.currentTime = 0;
    watch.focus({ preventScroll: true });
  });

  const showModel = $("#show-model");
  const revision = new URL(document.currentScript.src).search;
  const model = $("#model");
  if (location.protocol !== "file:") showModel.hidden = false;
  showModel.addEventListener("click", async () => {
    const open = model.hidden;
    model.hidden = !open;
    $(".swatches").hidden = open;
    $("#pick-model").hidden = $("#model-import").hidden = !open || !("webkitdirectory" in $("#model-files"));
    showModel.setAttribute("aria-expanded", String(open));
    showModel.textContent = open ? "收起角色模型" : "预览角色模型";
    if (!open) return;
    model.scrollIntoView({ block: "nearest" });
    try {
      await Promise.all([import("./hero-figure.js" + revision), import("./hero3d.js" + revision)]);
    } catch (error) {
      $("#model-status").textContent = "暂时无法加载演示，请刷新后重试。";
      console.error(error);
    }
  });

  function initChangelog(list) {
    const entries = $$(".cl", list);
    const directory = $$(".clnav__link");
    const scroll = $(".clnav__scroll");
    const picker = $("#cl-picker");
    const languages = $("#cl-lang");
    const languageKey = "mckuro.clang";
    let language = "zh";
    try {
      if (localStorage.getItem(languageKey) === "en") language = "en";
    } catch { /* Storage can be disabled in private browsing. */ }

    function applyLanguage() {
      list.dataset.clLang = language;
      for (const button of $$("button", languages)) {
        button.setAttribute("aria-pressed", String(button.dataset.lang === language));
      }
      for (const block of $$(".cl__en", list)) block.open = language === "en";
    }
    for (const button of $$("button", languages)) {
      button.addEventListener("click", () => {
        language = button.dataset.lang;
        applyLanguage();
        try { localStorage.setItem(languageKey, language); } catch { /* Session only. */ }
      });
    }

    for (const entry of entries) {
      const date = $(".cl__date", entry).textContent;
      picker.add(new Option("v" + entry.dataset.ver + " · " + date, entry.id));
    }
    picker.addEventListener("change", () => { location.hash = picker.value; });
    $(".cl__head").hidden = false;
    $(".cl__pager").hidden = entries.length === 1;
    applyLanguage();

    function adjacent(link, entry) {
      link.hidden = !entry;
      if (!entry) return;
      link.href = "#" + entry.id;
      $(".mono", link).textContent = "v" + entry.dataset.ver;
    }

    function revealSelection() {
      const active = $(".clnav__link[aria-current]").getBoundingClientRect();
      const box = scroll.getBoundingClientRect();
      if (active.top < box.top || active.bottom > box.bottom) {
        scroll.scrollTop += active.top - box.top - (box.height - active.height) / 2;
      }
    }

    function showRelease() {
      const id = location.hash.slice(1);
      const index = Math.max(0, entries.findIndex(entry => entry.id === id));
      const current = entries[index];
      for (const entry of entries) {
        entry.hidden = entry !== current;
        entry.open = entry === current;
      }
      $("#cl-version").textContent = "v" + current.dataset.ver;
      $("#cl-latest").hidden = index !== 0;
      $("#cl-date").textContent = $(".cl__date", current).textContent;
      languages.hidden = !current.hasAttribute("data-has-en");
      adjacent($("#cl-newer"), entries[index - 1]);
      adjacent($("#cl-older"), entries[index + 1]);
      picker.value = current.id;

      const active = directory[index];
      for (const link of directory) link.removeAttribute("aria-current");
      active.setAttribute("aria-current", "page");
      active.closest("details").open = true;
      revealSelection();
    }
    showRelease();
    window.addEventListener("resize", revealSelection);
    window.addEventListener("hashchange", () => {
      if (location.hash && !location.hash.startsWith("#rel-")) return;
      showRelease();
      window.scrollTo(0, 0);
    });
  }
})();
