(function () {
  var linkId = "wrappedHomeLink";

  function ensureLink() {
    var slot = document.querySelector(".customMenuOptions");
    if (slot && !document.getElementById(linkId)) {
      var link = document.createElement("a");
      link.id = linkId;
      link.className = "navMenuOption lnkMediaFolder emby-button";
      link.href = "#";
      link.innerHTML = '<span class="material-icons navMenuOptionIcon celebration" aria-hidden="true"></span><span class="navMenuOptionText">Jellyreel</span>';
      link.addEventListener("click", function (ev) {
        ev.preventDefault();
        openWrapped();
      });
      slot.insertBefore(link, slot.firstChild);
    }
    ensureAppMenu();
    ensureHeaderTab();
    ensureBanner();
    refreshPills();
  }

  var currentScript = document.currentScript;
  var configuredYear = parseInt(currentScript && currentScript.getAttribute("data-wrapped-year"), 10);
  var activeYear = (configuredYear >= 1970 && configuredYear <= 2100) ? configuredYear : new Date().getFullYear();

  function pillText() {
    return "Jellyreel \u2019" + String(activeYear).slice(-2);
  }

  function setLabel(link, text) {
    var label = link.querySelector(".navMenuOptionText, .MuiListItemText-primary");
    if (label) { label.textContent = text; return; }
    for (var n = 0; n < link.childNodes.length; n++) {
      if (link.childNodes[n].nodeType === 3 && link.childNodes[n].textContent.trim()) {
        link.childNodes[n].textContent = text;
      }
    }
  }

  // After Jellyreel has been opened once, its menu entries become an outlined gradient pill.
  function ensurePillStyle() {
    if (document.getElementById("wrappedPillStyle")) return;
    var style = document.createElement("style");
    style.id = "wrappedPillStyle";
    style.textContent = ".wrapped-pill{border:1.5px solid transparent !important;border-radius:999px !important;"
      + "background:linear-gradient(#181818,#181818) padding-box,linear-gradient(90deg,#d4ff33,#ff2e88) border-box !important;"
      + "color:#fff !important;font-weight:600 !important;margin:6px 10px !important;width:auto !important}"
      + ".wrapped-pill svg,.wrapped-pill .navMenuOptionIcon{color:#d4ff33 !important;fill:#d4ff33 !important}"
      + ".wrapped-pill .navMenuOptionText,.wrapped-pill .MuiListItemText-primary{font-weight:600 !important}"
      + "#wrappedTabLink.wrapped-pill{padding:.5em 1em !important;margin:0 10px !important}";
    document.head.appendChild(style);
  }

  function refreshPills() {
    if (!bannerSeen()) return;
    ensurePillStyle();
    ["wrappedHomeLink", "wrappedMuiLink", "wrappedTabLink"].forEach(function (id) {
      var link = document.getElementById(id);
      if (!link || link.classList.contains("wrapped-pill")) return;
      link.classList.add("wrapped-pill");
      setLabel(link, pillText());
    });
  }

  function isVisible(el) {
    var r = el.getBoundingClientRect();
    return r.width > 8 && r.height > 8;
  }

  function ensureAppMenu() {
    var existing = document.getElementById("wrappedMuiLink");
    if (existing && isVisible(existing)) return;
    var anchor = null;
    var placeAfter = false;
    var links = document.querySelectorAll("a.MuiButton-root, a.MuiListItemButton-root");
    for (var i = 0; i < links.length; i++) {
      var el = links[i];
      if (el.id === "wrappedMuiLink" || !isVisible(el)) continue;
      var href = el.getAttribute("href") || "";
      var isHome = href === "#/home";
      var isFavorites = href === "#/home?tab=1";
      if (!isHome && !isFavorites) continue;
      anchor = el;
      placeAfter = isHome;
      if (placeAfter) break;
    }
    if (!anchor) return;
    if (existing) (existing.closest("li[data-wrapped-item]") || existing).remove();
    var link = anchor.cloneNode(true);
    link.id = "wrappedMuiLink";
    link.href = "#";
    link.classList.remove("Mui-selected");
    link.removeAttribute("aria-current");
    setLabel(link, "Jellyreel");
    var icon = link.querySelector("svg");
    if (icon) {
      icon.removeAttribute("data-testid");
      icon.innerHTML = '<path d="M12 17.27 18.18 21l-1.64-7.03L22 9.24l-7.19-.61L12 2 9.19 8.63 2 9.24l5.46 4.73L5.82 21z"></path>';
    }
    link.addEventListener("click", function (ev) {
      ev.preventDefault();
      openWrapped();
    });
    var target = anchor;
    var node = link;
    if (anchor.parentElement && anchor.parentElement.tagName === "LI") {
      var item = anchor.parentElement.cloneNode(false);
      item.setAttribute("data-wrapped-item", "1");
      item.appendChild(link);
      target = anchor.parentElement;
      node = item;
    }
    target.insertAdjacentElement(placeAfter ? "afterend" : "beforebegin", node);
  }

  function onHomePage() {
    return /^#\/?home(\.html)?(\?|$)/.test(location.hash);
  }

  // The classic header (the 10.11 desktop default) has Home and Favorites as tab buttons, not MUI links.
  // The entry deliberately lacks .emby-tab-button so Jellyfin does not treat it as a third tab.
  function ensureHeaderTab() {
    var existing = document.getElementById("wrappedTabLink");
    var slider = document.querySelector(".headerTabs .emby-tabs-slider");
    var tab = slider && slider.querySelector('.emby-tab-button[data-index="1"]');
    // Library pages reuse this header for their own tabs.
    if (!onHomePage() || !tab) {
      if (existing) existing.remove();
      return;
    }
    if (existing && existing.parentNode === slider) return;
    if (!isVisible(tab)) return;
    if (existing) existing.remove();
    var from = window.getComputedStyle(tab);
    var link = document.createElement("button");
    link.type = "button";
    link.id = "wrappedTabLink";
    link.textContent = "Jellyreel";
    link.style.cssText = "background:none;border:0;cursor:pointer;vertical-align:middle;";
    ["color", "fontFamily", "fontSize", "fontWeight", "lineHeight", "paddingTop", "paddingRight", "paddingBottom", "paddingLeft"]
      .forEach(function (prop) { link.style[prop] = from[prop]; });
    link.addEventListener("click", openWrapped);
    slider.appendChild(link);
  }

  function hideJellyfinChrome() {
    if (!document.getElementById("wrappedHomeHideStyle")) {
      var style = document.createElement("style");
      style.id = "wrappedHomeHideStyle";
      style.textContent = "html.wrapped-home-open .MuiAppBar-root,"
        + "html.wrapped-home-open .MuiDrawer-root,"
        + "html.wrapped-home-open .mainDrawer,"
        + "html.wrapped-home-open .skinHeader{visibility:hidden !important}";
      document.head.appendChild(style);
    }
    document.documentElement.classList.add("wrapped-home-open");
  }

  // The banner shows on the home page until Jellyreel has been opened once for this season.
  var seenKey = "wrappedBannerSeen:" + activeYear;
  var bannerId = "wrappedHomeBanner";

  function bannerSeen() {
    try { return localStorage.getItem(seenKey) === "1"; } catch (e) { return false; }
  }

  function markSeen() {
    try { localStorage.setItem(seenKey, "1"); } catch (e) { }
    var banner = document.getElementById(bannerId);
    if (banner) banner.remove();
    refreshPills();
  }

  function ensureBanner() {
    if (bannerSeen() || document.getElementById(bannerId)) return;
    if (!onHomePage()) return;
    var sections = document.querySelectorAll(".homeSectionsContainer");
    var container = null;
    for (var i = 0; i < sections.length; i++) {
      if (isVisible(sections[i])) { container = sections[i]; break; }
    }
    if (!container) return;

    if (!document.getElementById("wrappedBannerStyle")) {
      var style = document.createElement("style");
      style.id = "wrappedBannerStyle";
      style.textContent = "@property --wb-angle{syntax:'<angle>';inherits:false;initial-value:0deg}"
        + "@keyframes wb-spin{to{--wb-angle:360deg}}"
        + "#" + bannerId + "{position:relative;display:flex;align-items:center;justify-content:space-between;gap:16px;"
        + "margin:1em 3.3% .5em;padding:1.3em 1.6em;border-radius:14px;color:#fff;"
        + "background:linear-gradient(#10091f,#10091f) padding-box,conic-gradient(from var(--wb-angle),#d4ff33,#ff2e88,#ff6b1a,#1b3bff,#d4ff33) border-box;"
        + "border:2px solid transparent;animation:wb-spin 6s linear infinite}"
        + "@media(prefers-reduced-motion:reduce){#" + bannerId + "{animation:none}}"
        + "#" + bannerId + " .wb-title{font-size:1.5em;line-height:1.15;font-weight:800}"
        + "#" + bannerId + " .wb-sub{color:#bbb;margin-top:.2em}"
        + "#" + bannerId + " .wb-go{background:linear-gradient(90deg,#d4ff33,#ff2e88);color:#0c0a14;font-weight:700;border:0;border-radius:999px;"
        + "padding:.6em 1.4em;cursor:pointer;font-size:1em;white-space:nowrap}"
        + "#" + bannerId + " .wb-x{position:absolute;top:4px;right:10px;background:none;border:0;color:#fff9;font-size:1.3em;cursor:pointer;line-height:1}"
        + "@media(max-width:600px){#" + bannerId + "{flex-direction:column;align-items:flex-start}}";
      document.head.appendChild(style);
    }

    var year = activeYear;
    var subText = year < new Date().getFullYear()
      ? "Tap to see what you watched in " + year + "."
      : "Tap to see what you watched this year.";
    var banner = document.createElement("div");
    banner.id = bannerId;
    banner.innerHTML = '<div><div class="wb-title">Jellyreel \u2019' + String(year).slice(-2) + ' is ready</div>'
      + '<div class="wb-sub">' + subText + '</div></div>'
      + '<button type="button" class="wb-go">Open</button>'
      + '<button type="button" class="wb-x" aria-label="Dismiss">\u00d7</button>';
    banner.querySelector(".wb-go").addEventListener("click", openWrapped);
    banner.querySelector(".wb-x").addEventListener("click", markSeen);
    container.parentNode.insertBefore(banner, container);
  }

  function openWrapped() {
    var api = window.ApiClient;
    if (!api || !api.ajax) return;
    markSeen();
    hideJellyfinChrome();
    var overlay = document.getElementById("wrappedHomeOverlay");
    if (!overlay) {
      overlay = document.createElement("div");
      overlay.id = "wrappedHomeOverlay";
      overlay.style.cssText = "position:fixed;inset:0;z-index:2147483000;background:#0c0a14;display:flex;flex-direction:column;";
      overlay.innerHTML = '<div style="display:flex;justify-content:flex-end;padding:8px 12px;flex:0 0 auto;">'
        + '<button type="button" id="wrappedHomeClose" style="font:600 14px system-ui,sans-serif;color:#fff;background:transparent;border:1px solid rgba(255,255,255,.35);border-radius:999px;padding:8px 14px;cursor:pointer;">Close</button>'
        + '</div><iframe id="wrappedHomeFrame" title="Jellyreel" style="flex:1 1 auto;border:0;width:100%;min-height:0;background:#0c0a14"></iframe>';
      overlay.querySelector("#wrappedHomeClose").addEventListener("click", function () {
        overlay.remove();
        document.documentElement.classList.remove("wrapped-home-open");
      });
    }
    document.body.appendChild(overlay);
    var frame = overlay.querySelector("#wrappedHomeFrame");
    if (frame.getAttribute("data-loaded")) return;
    api.ajax({ url: api.getUrl("Wrapped/Page"), type: "GET", dataType: "text" }).then(function (html) {
      frame.srcdoc = html;
      frame.setAttribute("data-loaded", "1");
    });
  }

  ensureLink();
  new MutationObserver(ensureLink).observe(document.documentElement, { childList: true, subtree: true });
})();
