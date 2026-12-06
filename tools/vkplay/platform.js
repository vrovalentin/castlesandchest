// VK Play browser preview. Contract: Scripts/Platform/Platform.jslib.
// JS API reference: https://documentation.vkplay.ru/hotbox/devdocs/pdfcopy/en/1119.pdf
// Cloud saves and advertising require separate integration; never simulate a paid view.
(function () {
  "use strict";
  var cfg = window.CastlesVKPlayConfig || {};
  var params = new URLSearchParams(window.location.search);
  var lang = params.get("lang") || navigator.language || "ru";
  var P = window.CastlesPlatform = {
    ready: false, name: "vkplay-preview", lang: /^(ru|be|uk|kk|uz)/i.test(lang) ? "ru" : "en",
    serverTime: 0, cloud: null, unity: null,
    connected: false, loginStatus: null, error: null
  };
  var settled = false, timeout;
  function send(method, value) {
    if (P.unity) P.unity.SendMessage("PlatformEvents", method, value);
  }
  function finish(error) {
    if (settled) return;
    settled = true;
    clearTimeout(timeout);
    P.error = error || null;
    P.ready = true;
    document.documentElement.lang = P.lang;
    if (error) console.warn("[VK Play preview] " + error);
  }
  document.addEventListener("visibilitychange", function () {
    send("OnHidden", document.hidden ? "1" : "0");
  });
  P.saveCloud = function () {}; // PlayerPrefs still persists locally; no cross-device sync.
  P.gameReady = function () {
    send("OnHidden", document.hidden ? "1" : "0");
  };
  P.gameplay = function () {}; // No Yandex GameplayAPI calls on VK Play.
  P.showRewarded = function () {
    // Releases the pending C# callback without granting a reward or leaving the game paused.
    send("OnAd", "error");
    var old = document.getElementById("vkplay-ad-message");
    if (old) old.remove();
    var message = document.createElement("div");
    message.id = "vkplay-ad-message";
    message.setAttribute("role", "status");
    message.textContent = P.lang === "ru" ? "Видео сейчас недоступно" : "Video is currently unavailable";
    message.style.cssText = "position:fixed;bottom:24px;left:50%;transform:translateX(-50%);z-index:20;max-width:85%;padding:12px 18px;border-radius:12px;background:#2e231a;color:#f0e6d6;font:16px sans-serif;text-align:center;pointer-events:none";
    document.body.appendChild(message);
    setTimeout(function () { message.remove(); }, 3000);
  };
  P.showInterstitial = function () {};

  if (!/^[1-9][0-9]*$/.test(String(cfg.gmrid || ""))) {
    finish("GMRID is not configured; local gameplay preview only.");
    return;
  }
  // The C# bootstrap waits six seconds. Settle before it; never claim a late connection succeeded.
  timeout = setTimeout(function () { finish("SDK connection timed out; local saves only."); }, 4000);
  var script = document.createElement("script");
  script.src = "https://vkplay.ru/app/" + cfg.gmrid + "/static/mailru.core.js";
  script.onerror = function () { finish("SDK script could not be loaded; local saves only."); };
  script.onload = function () {
    if (settled) return;
    if (typeof window.iframeApi !== "function") { finish("iframeApi is unavailable."); return; }
    try {
      Promise.resolve(window.iframeApi({
        appid: Number(cfg.gmrid),
        getLoginStatusCallback: function (status) { P.loginStatus = status; }
      })).then(function (api) {
        if (settled) return;
        if (!api || typeof api.getLoginStatus !== "function") { finish("Invalid JS API connection."); return; }
        P.connected = true;
        P.name = "vkplay";
        finish();
        try { api.getLoginStatus(); }
        catch (error) { console.warn("[VK Play] getLoginStatus: " + error); }
      }, function () { finish("JS API handshake failed; local saves only."); });
    } catch (error) { finish("JS API handshake failed; local saves only."); }
  };
  document.head.appendChild(script);
})();
