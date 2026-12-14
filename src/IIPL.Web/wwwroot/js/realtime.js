// SignalR connection to the attendance hub. Pages subscribe with IIPL.realtime.on(fn).
(function () {
    'use strict';
    const handlers = [];
    const indicator = document.getElementById('live-indicator');
    const realtime = { on: fn => handlers.push(fn), connected: false };
    window.IIPL.realtime = realtime;
    if (!window.signalR) { return; }

    const conn = new signalR.HubConnectionBuilder()
        .withUrl('/hubs/attendance')
        .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
        .configureLogging(signalR.LogLevel.Warning)
        .build();

    conn.on('attendanceChanged', msg => handlers.forEach(fn => { try { fn(msg); } catch (e) { console.error(e); } }));
    const setLive = on => { realtime.connected = on; if (indicator) { indicator.classList.toggle('d-none', !on); } };
    conn.onreconnecting(() => setLive(false));
    conn.onreconnected(() => setLive(true));
    conn.onclose(() => setLive(false));
    conn.start().then(() => setLive(true)).catch(err => console.warn('Live updates unavailable', err));
})();
