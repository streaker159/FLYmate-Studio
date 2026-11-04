// Flight Studio overlay client.
// Connects to the local telemetry WebSocket and updates panel fields.
// Reconnects automatically (spec §7).

(function () {
  "use strict";

  var statusEl = document.getElementById("status");
  var reconnectDelayMs = 1000;
  var maxReconnectDelayMs = 10000;
  var staleTimer = null;

  function field(payload, name) {
    var f = payload.fields && payload.fields[name];
    return f && f.value !== null && f.value !== undefined ? f.value : null;
  }

  function setText(id, value, fallback) {
    document.getElementById(id).textContent =
      value !== null && value !== undefined ? value : (fallback || "—");
  }

  function formatNumber(v, digits) {
    if (v === null || v === undefined) return null;
    return Number(v).toLocaleString("en-US", {
      minimumFractionDigits: 0,
      maximumFractionDigits: digits || 0
    });
  }

  function update(payload) {
    setText("alt", formatNumber(field(payload, "indicatedAltitudeFeet")));
    setText("ias", formatNumber(field(payload, "indicatedAirspeedKnots")));
    setText("gs", formatNumber(field(payload, "groundSpeedKnots")));
    setText("vs", formatNumber(field(payload, "verticalSpeedFpm")));
    setText("hdg", formatNumber(field(payload, "magneticHeadingDegrees")));
    setText("fuel", formatNumber(field(payload, "fuelPercent"), 1));

    var airline = field(payload, "airlineName");
    var flightNo = field(payload, "flightNumber");
    setText("flightno", airline && flightNo ? airline + " " + flightNo : flightNo);

    var dep = field(payload, "departureIcao") || "—";
    var dst = field(payload, "destinationIcao") || "—";
    setText("route", dep + " ➔ " + dst);
    setText("phase", payload.flightPhase === "Unknown" ? "" : payload.flightPhase, "");

    // Mark data stale if no update arrives for 5 seconds.
    if (staleTimer) clearTimeout(staleTimer);
    statusEl.style.display = "none";
    staleTimer = setTimeout(function () {
      statusEl.textContent = "Telemetry stale";
      statusEl.style.display = "block";
    }, 5000);
  }

  function connect() {
    var ws = new WebSocket("ws://" + location.host + "/ws/telemetry");

    ws.onopen = function () {
      reconnectDelayMs = 1000;
      statusEl.style.display = "none";
    };

    ws.onmessage = function (ev) {
      try {
        var payload = JSON.parse(ev.data);
        if (payload && payload.fields) update(payload);
      } catch (e) {
        // Ignore malformed frames.
      }
    };

    ws.onclose = function () {
      statusEl.textContent = "Waiting for Flight Studio…";
      statusEl.style.display = "block";
      setTimeout(connect, reconnectDelayMs);
      reconnectDelayMs = Math.min(reconnectDelayMs * 2, maxReconnectDelayMs);
    };

    ws.onerror = function () {
      ws.close();
    };
  }

  connect();
})();
