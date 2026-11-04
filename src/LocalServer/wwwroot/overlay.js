// FLYmate Studio overlay client.
// Loads its overlay configuration from /api/overlays/{id}, renders the
// configured panels on a fixed-size canvas scaled to the browser source,
// and updates values from the telemetry WebSocket.
// Config edits in Overlay Studio are pushed live — no reload needed.

(function () {
  "use strict";

  var statusEl = document.getElementById("status");
  var canvasEl = document.getElementById("canvas");
  var reconnectDelayMs = 1000;
  var maxReconnectDelayMs = 10000;
  var staleTimer = null;

  // Overlay id from the URL: /overlay → "default", /overlay/abc123 → "abc123".
  var pathParts = location.pathname.split("/").filter(Boolean);
  var requestedId = pathParts.length > 1 ? pathParts[1] : "default";

  var config = null;          // current overlay config
  var valueEls = {};          // field key → [value elements]
  var lastPayload = null;     // latest telemetry, reapplied after re-render

  function showStatus(text) {
    statusEl.textContent = text;
    statusEl.style.display = "block";
  }

  function hideStatus() {
    statusEl.style.display = "none";
  }

  // ----- Rendering -----

  function hexToRgb(hex) {
    var m = /^#?([0-9a-f]{6})$/i.exec(hex || "");
    if (!m) return "12, 16, 24";
    var n = parseInt(m[1], 16);
    return ((n >> 16) & 255) + ", " + ((n >> 8) & 255) + ", " + (n & 255);
  }

  function anchorStyles(panel) {
    var s = {};
    var a = panel.anchor;
    var x = panel.offsetX + "px";
    var y = panel.offsetY + "px";

    if (a.indexOf("Top") === 0) s.top = y;
    else if (a.indexOf("Bottom") === 0) s.bottom = y;
    else s.top = "calc(50% + " + panel.offsetY + "px)";

    if (a.indexOf("Left") >= 0) s.left = x;
    else if (a.indexOf("Right") >= 0) s.right = x;
    else s.left = "calc(50% + " + panel.offsetX + "px)";

    var tx = a.indexOf("Center") >= 0 && a.indexOf("Left") < 0 && a.indexOf("Right") < 0 ? "-50%" : "0";
    var ty = a.indexOf("Middle") === 0 ? "-50%" : "0";
    s.transform = "translate(" + tx + ", " + ty + ")";
    return s;
  }

  // ----- Canvas scaling -----

  // Render at the configured design size (e.g. 1920×1080) and scale to fit
  // the actual browser-source window so proportions are always correct.
  function rescale() {
    if (!config) return;
    var s = Math.min(window.innerWidth / config.width, window.innerHeight / config.height);
    canvasEl.style.width = config.width + "px";
    canvasEl.style.height = config.height + "px";
    canvasEl.style.transform = "scale(" + s + ")";
    canvasEl.style.left = ((window.innerWidth - config.width * s) / 2) + "px";
    canvasEl.style.top = ((window.innerHeight - config.height * s) / 2) + "px";
  }

  window.addEventListener("resize", rescale);

  function render() {
    // Remove previous panels.
    Array.prototype.slice.call(document.querySelectorAll(".panel")).forEach(function (el) {
      el.remove();
    });
    valueEls = {};

    if (!config) return;
    rescale();

    config.panels.forEach(function (panel) {
      var div = document.createElement("div");
      div.className = "panel"
        + (panel.orientation === "Vertical" ? " vertical" : "")
        + (panel.showLabels ? "" : " no-labels");

      div.style.fontSize = (14 * panel.scale) + "px";
      div.style.background = "rgba(" + hexToRgb(panel.backgroundColor) + ", " + panel.backgroundOpacity + ")";
      div.style.borderRadius = panel.cornerRadius + "px";
      div.style.color = panel.textColor;

      if (panel.showBorder && panel.backgroundOpacity >= 0.05) {
        div.style.border = "1px solid rgba(" + hexToRgb(panel.borderColor) + ", 0.55)";
      } else {
        div.style.border = "none";
      }

      if (panel.backgroundOpacity < 0.05) {
        div.style.boxShadow = "none";
      }

      var pos = anchorStyles(panel);
      Object.keys(pos).forEach(function (k) { div.style[k] = pos[k]; });

      panel.fields.forEach(function (field) {
        var fdiv = document.createElement("div");
        fdiv.className = "field";

        var label = document.createElement("span");
        label.className = "label";
        label.textContent = field.label;
        label.style.color = panel.labelColor;

        // Flight progress bar: a special element instead of a text value.
        if (field.key === "flightProgressBar") {
          var wrap = document.createElement("div");
          wrap.className = "progress-wrap";

          var track = document.createElement("div");
          track.className = "progress-track";

          var fill = document.createElement("div");
          fill.className = "progress-fill";
          fill.style.background = panel.accentColor;
          track.appendChild(fill);

          var pct = document.createElement("span");
          pct.className = "progress-pct";
          pct.textContent = "";
          pct.style.color = panel.textColor;

          wrap.appendChild(track);
          wrap.appendChild(pct);

          fdiv.appendChild(label);
          fdiv.appendChild(wrap);
          div.appendChild(fdiv);

          if (!valueEls.flightProgressPercent) valueEls.flightProgressPercent = [];
          valueEls.flightProgressPercent.push({
            el: pct,
            def: { key: "flightProgressPercent", decimals: 0 },
            bar: fill
          });
          return;
        }

        var value = document.createElement("span");
        value.className = "value";
        value.textContent = "—";
        value.style.color = panel.textColor;

        fdiv.appendChild(label);
        fdiv.appendChild(value);

        if (field.unit) {
          var unit = document.createElement("span");
          unit.className = "unit";
          unit.textContent = field.unit;
          unit.style.color = panel.labelColor;
          fdiv.appendChild(unit);
        }

        div.appendChild(fdiv);

        if (!valueEls[field.key]) valueEls[field.key] = [];
        valueEls[field.key].push({ el: value, def: field });
      });

      document.getElementById("canvas").appendChild(div);
    });

    if (lastPayload) update(lastPayload);
  }

  // ----- Telemetry updates -----

  function rawValue(payload, key) {
    if (key === "flightPhase") {
      if (payload.flightPhase === "Unknown") return null;
      // "TaxiOut" → "Taxi out"
      return payload.flightPhase.replace(/([a-z])([A-Z])/g, function (_, a, b) {
        return a + " " + b.toLowerCase();
      });
    }
    if (key === "route") {
      var dep = rawValue(payload, "departureIcao");
      var dst = rawValue(payload, "destinationIcao");
      return dep || dst ? (dep || "—") + " ➔ " + (dst || "—") : null;
    }
    var f = payload.fields && payload.fields[key];
    return f && f.value !== null && f.value !== undefined ? f.value : null;
  }

  function formatValue(v, def) {
    if (v === null || v === undefined) return "—";
    if (typeof v === "boolean") return v ? "Yes" : "No";
    if (typeof v === "number") {
      return v.toLocaleString("en-US", {
        minimumFractionDigits: 0,
        maximumFractionDigits: def.decimals || 0
      });
    }
    return String(v);
  }

  function update(payload) {
    lastPayload = payload;

    Object.keys(valueEls).forEach(function (key) {
      valueEls[key].forEach(function (entry) {
        var v = rawValue(payload, key);
        entry.el.textContent = formatValue(v, entry.def);
        if (entry.bar) {
          entry.bar.style.width = (typeof v === "number" ? Math.max(0, Math.min(100, v)) : 0) + "%";
          entry.el.textContent = typeof v === "number" ? Math.round(v) + "%" : "";
        }
      });
    });

    if (staleTimer) clearTimeout(staleTimer);
    hideStatus();
    staleTimer = setTimeout(function () {
      showStatus("Telemetry stale");
    }, 5000);
  }

  // ----- Config loading -----

  function loadConfig() {
    fetch("/api/overlays/" + encodeURIComponent(requestedId))
      .then(function (r) {
        if (!r.ok) throw new Error("not found");
        return r.json();
      })
      .then(function (cfg) {
        config = cfg;
        render();
      })
      .catch(function () {
        showStatus("Overlay not found — check the URL in Flight Studio");
      });
  }

  // ----- WebSocket -----

  function connect() {
    var ws = new WebSocket("ws://" + location.host + "/ws/telemetry");

    ws.onopen = function () {
      reconnectDelayMs = 1000;
      hideStatus();
    };

    ws.onmessage = function (ev) {
      try {
        var msg = JSON.parse(ev.data);
        if (!msg || !msg.type) return;

        if (msg.type === "telemetry" && msg.fields) {
          update(msg);
        } else if (msg.type === "config" && msg.overlay && config
          && msg.overlay.id === config.id) {
          config = msg.overlay;
          render();
        }
      } catch (e) {
        // Ignore malformed frames.
      }
    };

    ws.onclose = function () {
      showStatus("Waiting for FLYmate Studio…");
      setTimeout(connect, reconnectDelayMs);
      reconnectDelayMs = Math.min(reconnectDelayMs * 2, maxReconnectDelayMs);
    };

    ws.onerror = function () {
      ws.close();
    };
  }

  loadConfig();
  connect();
})();
