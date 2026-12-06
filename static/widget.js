/* SaleFlow CRM — khung chat trực tuyến cho website.
   Nhúng: <script src="https://crm.cua-ban.vn/widget.js" data-key="MÃ_NHÚNG" async></script> */
(function () {
  "use strict";
  if (window.__saleflowChat) return;
  window.__saleflowChat = true;
  var me = document.currentScript || document.querySelector('script[src*="widget.js"][data-key]');
  if (!me) return;
  var BASE = new URL(me.src, location.href).origin, KEY = me.getAttribute("data-key") || "";
  var LS = "sfw_" + KEY.slice(0, 8) + "_";
  var store = { get: function (k) { try { return localStorage.getItem(LS + k); } catch (e) { return null; } }, set: function (k, v) { try { localStorage.setItem(LS + k, v); } catch (e) {} } };
  var st = { vid: store.get("vid"), token: store.get("tok"), last: 0, open: false, cfg: null, unread: 0, timer: null, seen: +(store.get("seen") || 0) };

  function api(method, path, body) {
    return fetch(BASE + "/api/livechat/" + path, { method: method, headers: body ? { "Content-Type": "application/json" } : {}, body: body ? JSON.stringify(body) : undefined })
      .then(function (r) { return r.json().then(function (d) { if (!r.ok) throw new Error(d.detail || "Lỗi kết nối"); return d; }); });
  }
  function esc(s) { return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) { return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]; }); }

  var host = document.createElement("div");
  host.style.cssText = "position:fixed;z-index:2147483000;bottom:20px;right:20px";
  document.body.appendChild(host);
  var root = host.attachShadow ? host.attachShadow({ mode: "open" }) : host;
  root.innerHTML = '<style>' +
    ':host,*{box-sizing:border-box;font-family:-apple-system,BlinkMacSystemFont,"Segoe UI",Roboto,Arial,sans-serif}' +
    '.btn{width:60px;height:60px;border-radius:50%;border:0;cursor:pointer;color:#fff;box-shadow:0 8px 24px rgba(0,0,0,.2);display:grid;place-items:center;position:relative;transition:transform .15s}' +
    '.btn:hover{transform:scale(1.06)}.btn svg{width:28px;height:28px;fill:none;stroke:#fff;stroke-width:2;stroke-linecap:round;stroke-linejoin:round}' +
    '.badge{position:absolute;top:-2px;right:-2px;background:#ef4444;color:#fff;border-radius:999px;font-size:12px;font-weight:700;min-width:22px;height:22px;display:grid;place-items:center;padding:0 6px;border:2px solid #fff}' +
    '.panel{position:absolute;bottom:76px;right:0;width:370px;max-width:calc(100vw - 32px);height:560px;max-height:calc(100vh - 110px);background:#fff;border-radius:16px;box-shadow:0 16px 48px rgba(0,0,0,.22);display:flex;flex-direction:column;overflow:hidden}' +
    '.hd{padding:16px 18px;color:#fff;display:flex;gap:12px;align-items:center}.hd b{font-size:16px;display:block}.hd small{opacity:.9;font-size:12px;display:flex;gap:6px;align-items:center}' +
    '.dot{width:8px;height:8px;border-radius:50%;background:#4ade80;display:inline-block}.dot.off{background:#fbbf24}' +
    '.x{margin-left:auto;background:rgba(255,255,255,.18);border:0;color:#fff;width:32px;height:32px;border-radius:8px;cursor:pointer;font-size:18px}' +
    '.body{flex:1;overflow-y:auto;padding:16px;background:#f6f7fb;display:flex;flex-direction:column;gap:6px}' +
    '.m{max-width:80%;padding:9px 13px;border-radius:16px;font-size:14px;line-height:1.45;white-space:pre-wrap;word-wrap:break-word}' +
    '.m.me{align-self:flex-end;color:#fff;border-bottom-right-radius:4px}.m.ag{align-self:flex-start;background:#fff;color:#111827;border:1px solid #e5e7eb;border-bottom-left-radius:4px}' +
    '.who{font-size:11px;color:#6b7280;margin:6px 4px 0}.who.r{align-self:flex-end}' +
    '.ft{display:flex;gap:8px;padding:10px;border-top:1px solid #e5e7eb;background:#fff}' +
    '.ft textarea{flex:1;border:1px solid #e5e7eb;border-radius:10px;padding:10px;font-size:14px;resize:none;height:44px;max-height:120px;outline:none}' +
    '.ft textarea:focus,.f input:focus{border-color:#a5b4fc}.send{border:0;color:#fff;border-radius:10px;width:44px;cursor:pointer;display:grid;place-items:center}' +
    '.send svg{width:20px;height:20px;fill:none;stroke:#fff;stroke-width:2}' +
    '.f{padding:18px;display:grid;gap:10px}.f p{margin:0 0 4px;color:#374151;font-size:14px}.f input{border:1px solid #e5e7eb;border-radius:10px;padding:11px;font-size:14px;outline:none;width:100%}' +
    '.f button{border:0;color:#fff;border-radius:10px;padding:12px;font-size:15px;font-weight:600;cursor:pointer}.skip{background:none!important;color:#6b7280!important;font-weight:400!important;padding:4px!important;font-size:13px!important}' +
    '.note{font-size:12px;color:#6b7280;text-align:center;margin:4px 0}.hidden{display:none!important}.pw{font-size:11px;color:#9ca3af;text-align:center;padding:4px;background:#fff}' +
    '</style>' +
    '<div class="panel hidden" id="panel"><div class="hd" id="hd"><div><b id="title">Hỗ trợ trực tuyến</b><small><span class="dot" id="dot"></span><span id="status">Đang trực tuyến</span></small></div><button class="x" id="x" aria-label="Đóng">×</button></div>' +
    '<div class="body" id="body"></div>' +
    '<form class="f hidden" id="info"><p>Vui lòng để lại thông tin để chúng tôi hỗ trợ anh/chị tốt hơn:</p><input name="name" placeholder="Họ và tên" maxlength="100"><input name="phone" placeholder="Số điện thoại" maxlength="20" inputmode="tel"><button id="go">Bắt đầu trò chuyện</button><button type="button" class="skip" id="skip">Bỏ qua</button></form>' +
    '<form class="ft" id="ft"><textarea id="ta" placeholder="Nhập tin nhắn..." maxlength="4000"></textarea><button class="send" id="sendb" aria-label="Gửi"><svg viewBox="0 0 24 24"><path d="m22 2-7 20-4-9-9-4z"/><path d="M22 2 11 13"/></svg></button></form>' +
    '<div class="pw">Hỗ trợ bởi SaleFlow CRM</div></div>' +
    '<button class="btn" id="btn" aria-label="Mở khung chat"><svg viewBox="0 0 24 24"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg><span class="badge hidden" id="badge"></span></button>';
  function $(id) { return root.getElementById ? root.getElementById(id) : root.querySelector("#" + id); }

  function paint() {
    var c = (st.cfg && st.cfg.color) || "#4f46e5";
    $("btn").style.background = c; $("hd").style.background = c; $("sendb").style.background = c; $("go").style.background = c;
    Array.prototype.forEach.call(root.querySelectorAll(".m.me"), function (el) { el.style.background = c; });
  }
  function setOnline(on) { $("dot").className = "dot" + (on ? "" : " off"); $("status").textContent = on ? "Đang trực tuyến" : "Chúng tôi sẽ phản hồi sớm nhất"; }
  function add(m) {
    var b = $("body"), mine = m.from === "me";
    if (!mine) b.insertAdjacentHTML("beforeend", '<div class="who">' + esc(m.agent) + "</div>");
    b.insertAdjacentHTML("beforeend", '<div class="m ' + (mine ? "me" : "ag") + '"' + (mine ? ' style="background:' + ((st.cfg && st.cfg.color) || "#4f46e5") + '"' : "") + ">" + esc(m.text) + "</div>");
    b.scrollTop = b.scrollHeight;
  }
  function start(extra) {
    var body = { channel: "web", key: KEY, visitor_id: st.vid || undefined, page: location.href };
    for (var k in extra || {}) body[k] = extra[k];
    return api("POST", "session", body).then(function (d) {
      st.cfg = d; st.vid = d.visitor_id; st.token = d.token; store.set("vid", d.visitor_id); store.set("tok", d.token);
      $("title").textContent = d.title; setOnline(d.online); paint(); return d;
    });
  }
  function poll() {
    if (!st.token) return;
    api("GET", "messages?channel=web&visitor_id=" + encodeURIComponent(st.vid) + "&token=" + st.token + "&after=" + st.last).then(function (d) {
      setOnline(d.online);
      (d.messages || []).forEach(function (m) {
        st.last = Math.max(st.last, m.id); add(m);
        if (m.from !== "me" && m.id > st.seen) { if (st.open) { st.seen = m.id; store.set("seen", m.id); } else st.unread++; }
      });
      $("badge").textContent = st.unread; $("badge").classList.toggle("hidden", !st.unread);
    }).catch(function () {});
  }
  function schedule() { clearInterval(st.timer); st.timer = setInterval(poll, st.open ? 3000 : 15000); }
  function welcome() { if (!$("body").children.length && st.cfg) $("body").innerHTML = '<div class="m ag">' + esc(st.cfg.welcome) + "</div>"; }
  function openPanel() {
    st.open = true; st.unread = 0; $("badge").classList.add("hidden"); $("panel").classList.remove("hidden");
    var ready = st.cfg ? Promise.resolve(st.cfg) : start();
    ready.then(function (d) {
      welcome();
      var needInfo = d.ask_info && !d.has_conversation && !store.get("info");
      $("info").classList.toggle("hidden", !needInfo); $("ft").classList.toggle("hidden", needInfo);
      if (!needInfo) $("ta").focus();
      poll(); schedule();
    }).catch(function (e) { $("body").innerHTML = '<div class="note">' + esc(e.message) + "</div>"; });
  }
  $("btn").onclick = function () { st.open ? closePanel() : openPanel(); };
  function closePanel() { st.open = false; $("panel").classList.add("hidden"); schedule(); }
  $("x").onclick = closePanel;
  function infoDone() { store.set("info", "1"); $("info").classList.add("hidden"); $("ft").classList.remove("hidden"); $("ta").focus(); }
  $("info").onsubmit = function (e) {
    e.preventDefault();
    var f = e.target, name = f.name.value.trim(), phone = f.phone.value.trim();
    if (!name && !phone) return infoDone();
    start({ name: name || undefined, phone: phone || undefined }).then(function () { st.pendingInfo = { name: name, phone: phone }; infoDone(); });
  };
  $("skip").onclick = infoDone;
  $("ta").onkeydown = function (e) { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); $("ft").requestSubmit ? $("ft").requestSubmit() : $("ft").onsubmit(e); } };
  $("ft").onsubmit = function (e) {
    e.preventDefault();
    var t = $("ta").value.trim(); if (!t || !st.token) return;
    $("ta").value = "";
    api("POST", "messages", { channel: "web", visitor_id: st.vid, token: st.token, text: t }).then(function () {
      var p = st.pendingInfo; st.pendingInfo = null;
      if (p) return start({ name: p.name || undefined, phone: p.phone || undefined }); // attach contact info to the new conversation
    }).then(poll).catch(function (err) { $("ta").value = t; alert(err.message); });
  };
  if (st.token) { api("POST", "session", { channel: "web", key: KEY, visitor_id: st.vid }).then(function (d) { st.cfg = d; paint(); $("title").textContent = d.title; setOnline(d.online); if (d.has_conversation) { poll(); schedule(); } }).catch(function () {}); }
  else api("POST", "session", { channel: "web", key: KEY }).then(function (d) { st.cfg = d; st.vid = d.visitor_id; st.token = d.token; store.set("vid", d.visitor_id); store.set("tok", d.token); $("title").textContent = d.title; setOnline(d.online); paint(); }).catch(function () { host.remove(); });
})();
