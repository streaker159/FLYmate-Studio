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
  var currentScale = 1;       // canvas scale factor (design px → screen px)

  // Edit mode: enabled inside the Overlay Studio live preview (?edit=1).
  var editMode = new URLSearchParams(location.search).has("edit");
  // Sample mode: preview renders static demo data instead of live telemetry
  // (saves CPU — the preview only needs to show layout/styling).
  var sampleMode = new URLSearchParams(location.search).has("sample");
  if (editMode) {
    document.body.classList.add("edit");
  }

  function samplePayload() {
    function f(v) { return { value: v, availability: "Live" }; }
    return {
      type: "telemetry",
      flightPhase: "Climb",
      fields: {
        aircraftTitle: f("Sample Aircraft A320"),
        tailNumber: f("FM-DEMO"),
        indicatedAirspeedKnots: f(254),
        trueAirspeedKnots: f(291),
        groundSpeedKnots: f(288),
        indicatedAltitudeFeet: f(12500),
        heightAboveGroundFeet: f(11800),
        verticalSpeedFpm: f(1800),
        magneticHeadingDegrees: f(245),
        onGround: f(false),
        fuelPercent: f(68.4),
        gearDown: f(false),
        autopilotOn: f(true),
        seatbeltSignOn: f(true),
        windDirectionDegrees: f(240),
        windSpeedKnots: f(12),
        outsideAirTempCelsius: f(-8.5),
        localTime: f("14:32"),
        utcTime: f("12:32Z"),
        flightNumber: f("FM001"),
        airlineName: f("FLYmate Air"),
        departureIcao: f("KSEA"),
        destinationIcao: f("KPDX"),
        distanceRemainingNm: f(74),
        flightProgressPercent: f(42),
        ete: f("18m"),
        eta: f("12:50Z"),
        etaLocal: f("14:50"),
        elapsedTime: f("13m")
      }
    };
  }
  var drag = null;            // active drag/resize state

  function post(msg) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(msg);
    }
  }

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
    currentScale = s;
    canvasEl.style.width = config.width + "px";
    canvasEl.style.height = config.height + "px";
    canvasEl.style.transform = "scale(" + s + ")";
    canvasEl.style.left = ((window.innerWidth - config.width * s) / 2) + "px";
    canvasEl.style.top = ((window.innerHeight - config.height * s) / 2) + "px";
  }

  window.addEventListener("resize", rescale);

  function appendRouteCity(container, key) {
    if (!config.useManualRoute || !config.showRouteCities) return;
    var dep = config.departureCode && config.departureCity;
    var dst = config.destinationCode && config.destinationCity;
    var city;
    if (key === "departureIcao") city = dep;
    if (key === "destinationIcao") city = dst;
    if (key === "route" && (dep || dst)) city = (dep || "—") + " → " + (dst || "—");
    if (!city) return;
    var caption = document.createElement("small");
    caption.className = "route-city";
    caption.textContent = city;
    container.appendChild(caption);
  }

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

      if (panel.kind === "Image") {
        div.classList.add("image-panel");
        if (panel.imageUrl) {
          var img = document.createElement("img");
          img.src = panel.imageUrl;
          img.style.width = (panel.imageWidthPx || 200) + "px";
          img.style.opacity = panel.imageOpacity != null ? panel.imageOpacity : 1;
          img.style.borderRadius = panel.cornerRadius + "px";
          img.draggable = false;
          div.appendChild(img);
        }
      } else {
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

          var barW = panel.progressBarWidthPx || 320;
          var barH = panel.progressBarHeightPx || 8;

          function endpoint(key) {
            var span = document.createElement("span");
            span.className = "progress-endpoint";
            span.textContent = "—";
            span.style.color = panel.labelColor;
            var group = document.createElement("span");
            group.appendChild(span);
            appendRouteCity(group, key);
            wrap.appendChild(group);
            if (!valueEls[key]) valueEls[key] = [];
            valueEls[key].push({ el: span, def: { key: key, isText: true } });
          }

          if (panel.progressShowEndpoints) endpoint("departureIcao");

          var track = document.createElement("div");
          track.className = "progress-track";
          track.style.width = barW + "px";
          track.style.height = barH + "px";
          track.style.background = "rgba(" + hexToRgb(panel.progressTrackColor || "#8FA8CC") + ", 0.35)";

          var fill = document.createElement("div");
          fill.className = "progress-fill";
          fill.style.background = panel.accentColor;
          track.appendChild(fill);

          var plane = null;
          if (panel.progressShowPlane) {
            plane = document.createElement("span");
            plane.className = "progress-plane";
            plane.textContent = "✈";
            plane.style.fontSize = Math.max(12, Math.round(barH * 2.4)) + "px";
            plane.style.color = panel.textColor;
            track.appendChild(plane);
          }

          wrap.appendChild(track);

          if (panel.progressShowEndpoints) endpoint("destinationIcao");

          var pct = null;
          if (panel.progressShowPercent) {
            pct = document.createElement("span");
            pct.className = "progress-pct";
            pct.textContent = "";
            pct.style.color = panel.textColor;
            wrap.appendChild(pct);
          }

          fdiv.appendChild(label);
          fdiv.appendChild(wrap);
          div.appendChild(fdiv);

          if (!valueEls.flightProgressPercent) valueEls.flightProgressPercent = [];
          valueEls.flightProgressPercent.push({
            el: pct,
            def: { key: "flightProgressPercent", decimals: 0 },
            bar: fill,
            plane: plane
          });
          return;
        }

        var value = document.createElement("span");
        value.className = "value";
        value.textContent = "—";
        value.style.color = panel.textColor;

        fdiv.appendChild(label);
        fdiv.appendChild(value);
        appendRouteCity(fdiv, field.key);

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
      }

      if (editMode) {
        setupEditing(div, panel);
      }

      document.getElementById("canvas").appendChild(div);
    });

    if (lastPayload) update(lastPayload);
    else if (sampleMode) update(samplePayload());
    else if (config.useManualRoute) {
      ["route", "departureIcao", "destinationIcao"].forEach(function (key) {
        (valueEls[key] || []).forEach(function (entry) {
          entry.el.textContent = formatValue(rawValue({}, key), entry.def);
        });
      });
    }
  }

  // ----- Edit mode: drag to move, corner handle to resize -----

  function setupEditing(div, panel) {
    div.classList.add("editable");

    var handle = document.createElement("div");
    handle.className = "resize-handle";
    div.appendChild(handle);

    div.addEventListener("mousedown", function (e) {
      if (e.target === handle) return;
      drag = {
        mode: "move", div: div, panel: panel,
        startX: e.clientX, startY: e.clientY,
        startOffX: panel.offsetX, startOffY: panel.offsetY
      };
      selectPanel(div, panel);
      e.preventDefault();
    });

    handle.addEventListener("mousedown", function (e) {
      var img = div.querySelector("img");
      drag = {
        mode: "resize", div: div, panel: panel,
        startX: e.clientX, startY: e.clientY,
        startScale: panel.scale,
        startWidth: panel.kind === "Image" && img ? img.offsetWidth : div.offsetWidth,
        img: img
      };
      selectPanel(div, panel);
      e.preventDefault();
      e.stopPropagation();
    });
  }

  function selectPanel(div, panel) {
    Array.prototype.slice.call(document.querySelectorAll(".panel.selected")).forEach(function (p) {
      p.classList.remove("selected");
    });
    div.classList.add("selected");
    post({ type: "select", panelId: panel.id });
  }

  document.addEventListener("mousemove", function (e) {
    if (!drag) return;
    var dx = (e.clientX - drag.startX) / currentScale;
    var dy = (e.clientY - drag.startY) / currentScale;

    if (drag.mode === "move") {
      // Deltas map onto offsets according to the anchor's direction.
      var a = drag.panel.anchor;
      var sx = a.indexOf("Right") >= 0 ? -1 : 1;
      var sy = a.indexOf("Bottom") === 0 ? -1 : 1;
      drag.panel.offsetX = Math.round(drag.startOffX + dx * sx);
      drag.panel.offsetY = Math.round(drag.startOffY + dy * sy);
      var pos = anchorStyles(drag.panel);
      Object.keys(pos).forEach(function (k) { drag.div.style[k] = pos[k]; });
    } else if (drag.mode === "resize") {
      if (drag.panel.kind === "Image" && drag.img) {
        var w = Math.max(20, Math.min(4000, Math.round(drag.startWidth + dx)));
        drag.panel.imageWidthPx = w;
        drag.img.style.width = w + "px";
      } else {
        var factor = (drag.startWidth + dx) / drag.startWidth;
        var s = Math.max(0.3, Math.min(3, drag.startScale * factor));
        drag.panel.scale = Math.round(s * 100) / 100;
        drag.div.style.fontSize = (14 * drag.panel.scale) + "px";
      }
    }
  });

  document.addEventListener("mouseup", function () {
    if (!drag) return;

    if (drag.mode === "move") {
      post({
        type: "move", panelId: drag.panel.id,
        offsetX: drag.panel.offsetX, offsetY: drag.panel.offsetY
      });
    } else if (drag.mode === "resize") {
      if (drag.panel.kind === "Image") {
        post({ type: "resize", panelId: drag.panel.id, width: drag.panel.imageWidthPx });
      } else {
        post({ type: "resize", panelId: drag.panel.id, scale: drag.panel.scale });
      }
    }

    drag = null;
  });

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
    if (config && config.useManualRoute) {
      if (key === "departureIcao" && config.departureCode) return config.departureCode;
      if (key === "destinationIcao" && config.destinationCode) return config.destinationCode;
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
        if (entry.el) entry.el.textContent = formatValue(v, entry.def);
        if (entry.bar) {
          var pct = typeof v === "number" ? Math.max(0, Math.min(100, v)) : 0;
          entry.bar.style.width = pct + "%";
          if (entry.plane) entry.plane.style.left = pct + "%";
          if (entry.el) entry.el.textContent = typeof v === "number" ? Math.round(v) + "%" : "";
        }
      });
    });

    if (staleTimer) clearTimeout(staleTimer);
    hideStatus();
    if (!sampleMode) {
      staleTimer = setTimeout(function () {
        showStatus("Telemetry stale");
      }, 5000);
    }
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
        if (sampleMode) update(samplePayload());
      })
      .catch(function () {
        showStatus("Overlay not found — check the URL in Flight Studio");
      });
  }

  // ----- WebSocket -----

  var hadOpen = false;

  function connect() {
    var ws = new WebSocket("ws://" + location.host + "/ws/telemetry");

    ws.onopen = function () {
      reconnectDelayMs = 1000;
      hideStatus();
      // After a reconnect (e.g. FLYmate Studio restarted), the layout may have
      // changed while we were disconnected — always re-fetch it.
      if (hadOpen) {
        loadConfig();
      }
      hadOpen = true;
    };

    ws.onmessage = function (ev) {
      try {
        var msg = JSON.parse(ev.data);
        if (!msg || !msg.type) return;

        if (msg.type === "telemetry" && msg.fields) {
          if (!sampleMode) update(msg);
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
