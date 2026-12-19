"use strict";
/* Telesale — giai đoạn 1
   - Gọi tiếp: màn hình nhân viên gọi ra theo chiến dịch (xem trước rồi gọi), chọn kết quả, hẹn gọi lại, tự sang số kế tiếp
   - Chiến dịch gọi: tạo / sửa chiến dịch, nhân viên tham gia, quy tắc gọi lại, thu hồi, khung giờ, kịch bản; theo dõi tiến độ
   - Kho data & phân bổ: nhập Excel/CSV hoặc lấy từ CRM, chống trùng, chia đều / thu hồi, danh sách không gọi
   - Lịch gọi lại: các cuộc hẹn quá hạn / hôm nay / sắp tới
   Nạp sau calls.js, trước app.js; dùng các hàm chung ($, api, icon, avatar, dial...) lúc chạy. */

const TS = { outcomes: [], badgeTimer: null, auto: null };
const TS_KEY = "sf_telesale";
const tsSt = () => { try { return JSON.parse(localStorage.getItem(TS_KEY) || "{}"); } catch { return {}; } };
const tsSave = (o) => { try { localStorage.setItem(TS_KEY, JSON.stringify({ ...tsSt(), ...o })); } catch { /* bỏ qua */ } };
const TS_STATUS = { draft: "Bản nháp", running: "Đang chạy", paused: "Tạm dừng", ended: "Đã kết thúc" };
const TS_STATUS_PILL = { draft: "low", running: "won", paused: "qualified", ended: "lost" };
const TS_STATE = { new: "Chưa gọi", retry: "Gọi lại tự động", callback: "Hẹn gọi lại", done: "Đã xong", dnc: "Không gọi" };
const TS_STATE_PILL = { new: "new", retry: "qualified", callback: "contacted", done: "won", dnc: "lost" };
const TS_RES_PILL = { noanswer: "low", busy: "low", wrong: "lost", callback: "contacted", interested: "qualified", won: "won", rejected: "lost", dnc: "lost" };
const tsPct = (v) => `${(v || 0).toLocaleString("vi-VN")}%`;
const tsNum = (v) => (v || 0).toLocaleString("vi-VN");
const tsBar = (p, cls = "") => `<div class="ts-prog ${cls}"><i style="width:${Math.min(100, p || 0)}%"></i></div>`;
/* datetime-local theo giờ Việt Nam ↔ ISO (UTC không múi giờ) của máy chủ */
const vnLocal = (d) => new Date(d.getTime() + 7 * 3600e3).toISOString().slice(0, 16);
const vnFromIso = (iso) => (iso ? vnLocal(parseDt(iso)) : "");
const tsWhen = (iso) => {
  if (!iso) return "—";
  const d = parseDt(iso), now = new Date();
  const day = (x) => new Date(x.getTime() + 7 * 3600e3).toISOString().slice(0, 10);
  const hm = new Date(d.getTime() + 7 * 3600e3).toISOString().slice(11, 16);
  const diff = (new Date(day(d)) - new Date(day(now))) / 864e5;
  return diff === 0 ? `${hm} hôm nay` : diff === 1 ? `${hm} ngày mai` : diff === -1 ? `${hm} hôm qua` : `${hm} ${fmtDate(iso)}`;
};
const tsUsers = () => (S.users || []).filter((u) => u.active);

/* ------------------------------------------------------------ số trên menu (cuộc gọi lại đến giờ) */
async function tsBadge() {
  try {
    const r = await api("GET", "/telesale/badge");
    const el = $("#navTsDue");
    if (el) { el.textContent = r.due; el.classList.toggle("hidden", !r.due); }
    $$(".ts-nav").forEach((a) => a.classList.toggle("hidden", !(r.member || isManager()) || (a.classList.contains("lead-only") && !isManager())));
  } catch { /* bỏ qua */ }
}
function tsInit() {
  clearInterval(TS.badgeTimer);
  tsBadge();
  TS.badgeTimer = setInterval(tsBadge, 60000);
}

/* ================================================================== GỌI TIẾP */
async function viewDial(params) {
  const v = $("#view");
  clearTimeout(TS.auto);
  let my;
  try { my = await api("GET", "/telesale/my"); } catch (e) { v.innerHTML = `<div class="card"><div class="empty">${esc(e.message)}</div></div>`; return; }
  TS.outcomes = my.outcomes;
  const camps = my.campaigns;
  if (!camps.length) {
    v.innerHTML = `<div class="page-head"><div class="titles"><h1>Gọi tiếp</h1><p>Màn hình gọi ra theo chiến dịch</p></div></div>
      <div class="card"><div class="empty">${icon("phone")}<p><b>Bạn chưa tham gia chiến dịch nào đang chạy.</b></p><p class="muted">${isManager() ? 'Tạo chiến dịch và thêm nhân viên trong <a href="#/campaigns">Chiến dịch gọi</a>, nhập data trong <a href="#/tsdata">Kho data &amp; phân bổ</a>.' : "Nhờ quản lý thêm bạn vào một chiến dịch."}</p></div></div>`;
    return;
  }
  const st = { camp: +(params.get("c") || my.current?.campaign_id || tsSt().camp || 0), contact: my.current, tab: "due", outcome: null, steps: 0, saving: false };
  if (!camps.some((c) => c.id === st.camp)) st.camp = camps[0].id;
  const camp = () => camps.find((c) => c.id === st.camp);

  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Gọi tiếp</h1><p id="tsSub"></p></div>
      <div class="row" style="gap:8px;flex-wrap:wrap"><select id="tsCamp" title="Chiến dịch">${camps.map((c) => `<option value="${c.id}" ${c.id === st.camp ? "selected" : ""}>${esc(c.name)}</option>`).join("")}</select>
      <label class="ts-auto" title="Sau khi lưu kết quả, tự bấm gọi số kế tiếp sau 5 giây"><input type="checkbox" id="tsAuto" ${tsSt().auto ? "checked" : ""}> Tự gọi số kế tiếp</label></div></div>
    <div class="grid kpis ts-kpis" id="tsKpi"></div>
    <div class="ts-dial"><div class="card ts-queue" id="tsQueue"></div><div id="tsMain"></div><div class="card ts-res" id="tsRes"></div></div>`;

  const kpis = () => {
    const t = my.today, c = camp();
    const k = (cls, ic, l, val, s) => `<div class="card kpi"><div class="ic ${cls}">${icon(ic)}</div><div><div class="l">${l}</div><div class="v">${val}</div>${s ? `<div class="s">${s}</div>` : ""}</div></div>`;
    $("#tsKpi").innerHTML = k("c-sky", "phone", "Cuộc gọi hôm nay", tsNum(t.attempts), `${tsNum(t.connected)} cuộc kết nối`)
      + k("c-green", "check", "Tỷ lệ kết nối", t.attempts ? Math.round((100 * t.connected) / t.attempts) + "%" : "—", "trên số cuộc đã ghi kết quả")
      + k("c-violet", "clock", "Thời gian đàm thoại", dur(t.talk_sec), "gọi ra hôm nay")
      + k("c-amber", "star", "Quan tâm · Chốt đơn", `${t.interested} · ${t.won}`, `${t.callbacks} lịch hẹn mới`)
      + k("c-red", "bell", "Gọi lại đến giờ", tsNum(c?.due), t.overdue ? `<span style="color:var(--bad)">${t.overdue} cuộc hẹn quá giờ</span>` : `${c?.callbacks_today || 0} hẹn trong hôm nay`);
    const w = c?.window_error;
    $("#tsSub").innerHTML = `Chiến dịch <b>${esc(c?.name || "")}</b> · giờ gọi ${esc(c?.call_from || "")}–${esc(c?.call_to || "")}${w ? ` · <span style="color:var(--bad)">${esc(w)}</span>` : ""}${c && !c.member ? ' · <span class="muted">(bạn xem với quyền quản lý)</span>' : ""}`;
  };

  // ------------------------------------------------ danh sách cần gọi (cột trái)
  const loadQueue = async () => {
    let q;
    try { q = await api("GET", `/telesale/queue?campaign_id=${st.camp}`); } catch { return; }
    const tabs = [["due", "Đến hạn", q.counts.due], ["fresh", "Mới", q.counts.fresh], ["later", "Hẹn sau", q.counts.later]];
    const list = q[st.tab] || [];
    const row = (c) => `<button class="ts-qrow ${st.contact?.id === c.id ? "on" : ""}" data-open="${c.id}">${avatar(c.name, null, "sm")}<div class="grow"><b class="ell">${esc(c.name)}</b><small class="ell">${esc(c.phone)}${c.last_result_label ? " · " + esc(c.last_result_label) : c.source ? " · " + esc(c.source) : ""}</small></div>
      ${c.state === "callback" ? `<em class="${parseDt(c.next_call_at) < new Date() ? "late" : "due"}">${tsWhen(c.next_call_at).replace(" hôm nay", "")}</em>` : c.state === "retry" ? `<em class="miss">Lần ${c.attempts + 1}</em>` : c.agent_id ? '<em class="new">Của tôi</em>' : '<em class="pool">Kho chung</em>'}</button>`;
    $("#tsQueue").innerHTML = `<h3>Danh sách cần gọi</h3>
      <div class="seg ts-qtabs">${tabs.map(([k, l, n]) => `<button class="${st.tab === k ? "on" : ""}" data-tab="${k}">${l}<span class="n">${n}</span></button>`).join("")}</div>
      <div class="ts-qlist">${list.map(row).join("") || `<p class="muted ts-qempty">${st.tab === "due" ? "Không có cuộc gọi lại nào đến hạn hôm nay." : st.tab === "fresh" ? "Hết data mới." : "Không có lịch hẹn sau hôm nay."}</p>`}</div>
      ${st.tab === "fresh" && q.counts.fresh > list.length ? `<p class="muted ts-qmore">+${tsNum(q.counts.fresh - list.length)} số khác</p>` : ""}`;
    $$("[data-tab]", $("#tsQueue")).forEach((b) => (b.onclick = () => { st.tab = b.dataset.tab; loadQueue(); }));
    $$("[data-open]", $("#tsQueue")).forEach((b) => (b.onclick = () => openContact(+b.dataset.open)));
  };

  // ------------------------------------------------ số đang gọi (giữa)
  const drawMain = () => {
    const m = $("#tsMain");
    const c = st.contact;
    if (!c) {
      const w = camp()?.window_error;
      m.innerHTML = `<div class="card ts-start">${icon("phone")}<h2>${st.msg ? esc(st.msg) : "Sẵn sàng gọi"}</h2>
        <p class="muted">${w ? esc(w) : "Hệ thống chọn số theo thứ tự: cuộc hẹn đã đến giờ → gọi lại tự động → data của bạn → kho chung."}</p>
        <button class="btn primary big" id="tsNext" ${w ? "disabled" : ""}>${icon("play", "sm")}${st.msg ? "Thử lấy số lại" : "Bắt đầu gọi"}</button></div>`;
      $("#tsNext").onclick = (e) => busy(e.currentTarget, () => next());
      return;
    }
    const crm = c.crm;
    const steps = (c.campaign?.script || "").split(/\n\s*\n/).map((s) => s.trim()).filter(Boolean);
    const fields = c.campaign?.fields || [];
    const data = c.data || {};
    const extra = [...fields.filter((f) => data[f] != null), ...Object.keys(data).filter((k) => !fields.includes(k))].map((k) => [k, /(hạn\s*mức|số\s*tiền|dư\s*nợ|tiền|vnđ|vnd|giá|limit|amount|balance)/i.test(k) && /^\d{4,}$/.test(String(data[k]).trim()) ? Number(data[k]).toLocaleString("vi-VN") + " ₫" : data[k]]);
    const info = [
      ["Mã khách hàng", c.external_id],
      ...extra,
      ["Nguồn data", c.source], ["Thông tin thêm", c.info], ["Số lần đã gọi", `${c.attempts} lần${c.campaign ? ` (tối đa ${c.campaign.max_attempts} lần nếu không nghe máy)` : ""}`],
      ["Kết quả gần nhất", c.last_result_label ? `${c.last_result_label}${c.last_call_at ? " · " + ago(c.last_call_at) : ""}` : null],
      ["Hẹn gọi lại", c.state === "callback" && c.next_call_at ? tsWhen(c.next_call_at) : null],
      [crm?.type === "customer" ? "Khách hàng" : "Khách tiềm năng", crm ? `${crm.vip ? "★ " : ""}${crm.name}${crm.status ? " · " + (LABELS.status?.[crm.status] || crm.status) : ""}` : null],
      ["Công ty", crm?.company], ["Phụ trách CRM", crm?.owner_name], [crm?.type === "customer" ? "Ghi chú" : "Nhu cầu", crm?.note], ["Ghi chú telesale", c.note],
    ].filter(([, x]) => x);
    const hist = [...(c.history || []).map((h) => ({ at: h.created_at, html: `${pill(TS_RES_PILL[h.result] || "low", h.result_label)} <small class="muted">${esc(h.agent_name || "")}${h.talk_sec ? " · " + mmss(h.talk_sec) : ""}</small>${h.note ? `<div>${esc(h.note)}</div>` : ""}` })),
      ...(c.calls || []).filter((x) => !(c.history || []).some((h) => h.call_id === x.id)).map((x) => ({ at: x.started_at, html: `<span class="muted">${x.direction === "in" ? "↙ Gọi vào" : "↗ Gọi ra"} · ${esc(x.result_label || "")}${x.result === "answered" ? " " + mmss(x.talk_sec) : ""}${x.agent_name ? " · " + esc(x.agent_name) : ""}</span>` }))]
      .sort((a, b) => parseDt(b.at) - parseDt(a.at)).slice(0, 12);
    m.innerHTML = `<div class="ts-callbar card">${avatar(c.name, null, "")}<div class="grow"><b class="ts-name">${esc(c.name)}</b>
        <div class="ts-phone">${esc(c.phone)}${c.phone2 ? ` <span class="muted">· phụ ${esc(c.phone2)}</span>` : ""}${c.email ? ` · <span class="muted">${esc(c.email)}</span>` : ""}</div>
        <small class="muted">${esc(TS_STATE[c.state] || c.state)}${c.agent_name ? " · đang giữ: " + esc(c.agent_name) : ""}</small></div>
        <div class="ts-acts"><button class="btn primary ts-call" id="tsCall">${icon("phone", "sm")}Gọi</button>${c.phone2 ? `<button class="btn" id="tsCall2" title="Gọi số phụ ${esc(c.phone2)}">${icon("phone", "sm")}Số phụ</button>` : ""}
        ${crm ? `<button class="btn" id="tsCrm" title="Mở hồ sơ trong CRM">${icon("user", "sm")}Hồ sơ</button>` : ""}
        <button class="btn" id="tsSkip" title="Để sau 30 phút, lấy số khác">Bỏ qua</button></div></div>
      ${info.length ? `<div class="card ts-info"><dl>${info.map(([k, x]) => `<div><dt>${esc(k)}</dt><dd>${esc(x)}</dd></div>`).join("")}</dl></div>` : ""}
      ${steps.length ? `<div class="card ts-script"><h3>Kịch bản gọi <span class="muted">· bước ${Math.min(st.steps + 1, steps.length)}/${steps.length}</span></h3>${steps.map((s, i) => `<div class="ts-step ${i < st.steps ? "done" : i === st.steps ? "on" : ""}" data-step="${i}"><b class="n">${i + 1}</b><div>${esc(s).replace(/\n/g, "<br>")}</div></div>`).join("")}</div>` : ""}
      <div class="card ts-hist"><h3>Lịch sử liên hệ</h3>${hist.length ? hist.map((h) => `<div class="ts-hrow"><small class="muted">${fmtTime(h.at)}</small><div>${h.html}</div></div>`).join("") : '<p class="muted" style="margin:0">Chưa liên hệ lần nào.</p>'}</div>`;
    const ctxIds = { lead_id: crm?.type === "lead" ? crm.id : null, customer_id: crm?.type === "customer" ? crm.id : null };
    $("#tsCall").onclick = () => dial(c.phone, ctxIds);
    $("#tsCall2")?.addEventListener("click", () => dial(c.phone2, ctxIds));
    $("#tsCrm")?.addEventListener("click", () => openDetail(crm.type, crm.id));
    $("#tsSkip").onclick = (e) => busy(e.currentTarget, async () => { await api("POST", `/telesale/contacts/${c.id}/skip`); st.contact = null; await next(); });
    $$("[data-step]", m).forEach((el) => (el.onclick = () => { st.steps = +el.dataset.step; drawMain(); }));
  };

  // ------------------------------------------------ kết quả cuộc gọi (cột phải)
  const quick = () => {
    const now = new Date(), vn = (h, m, addDay) => { const d = new Date(now.getTime() + 7 * 3600e3); d.setUTCDate(d.getUTCDate() + (addDay ? 1 : 0)); d.setUTCHours(h, m, 0, 0); return new Date(d.getTime() - 7 * 3600e3); };
    const list = [["+1 giờ", new Date(now.getTime() + 3600e3)], ["+2 giờ", new Date(now.getTime() + 7200e3)]];
    const vh = new Date(now.getTime() + 7 * 3600e3).getUTCHours();
    if (vh < 13) list.push(["14:00 hôm nay", vn(14, 0)]);
    if (vh < 17) list.push(["17:00 hôm nay", vn(17, 0)]);
    list.push(["9:00 mai", vn(9, 0, true)], ["14:00 mai", vn(14, 0, true)]);
    return list;
  };
  const drawRes = () => {
    const r = $("#tsRes"), c = st.contact;
    if (!c) { r.innerHTML = `<h3>Kết quả cuộc gọi</h3><p class="muted">Lấy một số để bắt đầu. Phím tắt: <b>1–8</b> chọn kết quả, <b>Ctrl + Enter</b> lưu.</p>`; return; }
    const o = TS.outcomes.find((x) => x.code === st.outcome);
    const needTime = o && ["callback", "positive", "retry"].includes(o.kind);
    r.innerHTML = `<h3>Kết quả cuộc gọi</h3>
      <div class="ts-out">${TS.outcomes.map((x, i) => `<button class="k-${x.kind} ${st.outcome === x.code ? "on" : ""}" data-out="${x.code}"><kbd>${i + 1}</kbd>${esc(x.label)}</button>`).join("")}</div>
      ${needTime ? `<label class="ts-fld"><span>${o.kind === "callback" ? 'Hẹn gọi lại lúc <b style="color:var(--bad)">*</b>' : o.kind === "retry" ? "Hẹn giờ gọi lại (để trống = tự gọi lại theo quy tắc)" : "Hẹn gọi lại (không bắt buộc)"}</span>
        <input type="datetime-local" id="tsCb" value="${esc(st.cb || "")}"></label>
        <div class="ts-quick">${quick().map(([l, d]) => `<button type="button" data-q="${vnLocal(d)}" class="${st.cb === vnLocal(d) ? "on" : ""}">${l}</button>`).join("")}</div>` : ""}
      ${o && ["positive", "callback", "won"].includes(o.kind) ? `<label class="ts-fld">Nhu cầu của khách<input id="tsNeed" value="${esc(st.need || "")}" placeholder="VD: nâng cấp gói VIP, ngân sách 3–4 triệu"></label>` : ""}
      <label class="ts-fld">Ghi chú<textarea id="tsNote" rows="3" placeholder="Nội dung trao đổi, lưu ý cho lần gọi sau...">${esc(st.note || "")}</textarea></label>
      <button class="btn primary big" id="tsSave" ${st.outcome ? "" : "disabled"}>${icon("check", "sm")}Lưu &amp; sang số kế tiếp</button>
      <p class="muted ts-hint">${o?.kind === "positive" || o?.kind === "won" || o?.kind === "callback" ? (c.crm ? "Ghi hoạt động vào hồ sơ CRM của khách." : "Tự tạo khách tiềm năng trong CRM.") : o?.kind === "dnc" ? "Số này sẽ vào danh sách không gọi cho mọi chiến dịch." : o?.kind === "retry" ? "Tự lên lịch gọi lại theo quy tắc của chiến dịch." : "Phím tắt: 1–8 chọn kết quả · Ctrl + Enter lưu."}</p>`;
    $$("[data-out]", r).forEach((b) => (b.onclick = () => { keep(); st.outcome = b.dataset.out; drawRes(); }));
    $$("[data-q]", r).forEach((b) => (b.onclick = () => { keep(); st.cb = b.dataset.q; drawRes(); }));
    $("#tsSave").onclick = (e) => busy(e.currentTarget, save);
  };
  const keep = () => { st.note = $("#tsNote")?.value ?? st.note; st.need = $("#tsNeed")?.value ?? st.need; st.cb = $("#tsCb")?.value ?? st.cb; };
  const reset = () => { st.outcome = null; st.note = st.need = st.cb = ""; st.steps = 0; };

  const save = async () => {
    if (!st.contact || st.saving) return;
    keep();
    st.saving = true;
    try {
      await api("POST", `/telesale/contacts/${st.contact.id}/result`, { result: st.outcome, note: st.note || null, need: st.need || null, callback_at: st.cb || null });
      const o = TS.outcomes.find((x) => x.code === st.outcome);
      toast(`Đã lưu: ${o?.label || st.outcome}`);
      st.contact = null; reset();
      await refreshMy();
      await next(true);
    } finally { st.saving = false; }
  };
  const refreshMy = async () => { try { my = await api("GET", "/telesale/my"); const c = my.campaigns.find((x) => x.id === st.camp); if (c) Object.assign(camp(), c); my.today && kpis(); } catch { /* bỏ qua */ } tsBadge(); };
  const show = (c, msg) => { st.contact = c; st.msg = msg || null; reset(); drawMain(); drawRes(); loadQueue(); };
  const next = async (afterSave) => {
    clearTimeout(TS.auto);
    let r;
    try { r = await api("POST", "/telesale/next", { campaign_id: st.camp }); } catch (e) { show(null, e.message); return; }
    show(r.contact, r.message);
    if (afterSave && r.contact && $("#tsAuto")?.checked) autoDial(r.contact);
  };
  const autoDial = (c) => {
    let n = 5;
    const tick = () => {
      const b = $("#tsCall");
      if (!b || st.contact?.id !== c.id) return;
      if (n === 0) { b.click(); return; }
      b.innerHTML = `${icon("phone", "sm")}Gọi sau ${n}s <span class="ts-cancel" title="Dừng tự gọi">✕</span>`;
      $(".ts-cancel", b).onclick = (e) => { e.stopPropagation(); clearTimeout(TS.auto); b.innerHTML = `${icon("phone", "sm")}Gọi`; };
      n--; TS.auto = setTimeout(tick, 1000);
    };
    tick();
  };
  const openContact = async (id) => {
    if (st.contact?.id === id) return;
    try { const r = await api("POST", `/telesale/contacts/${id}/open`); clearTimeout(TS.auto); show(r.contact); } catch (e) { fail(e); }
  };

  $("#tsCamp").onchange = async (e) => {
    if (st.contact) await api("POST", `/telesale/contacts/${st.contact.id}/skip`).catch(() => {});
    st.camp = +e.target.value; tsSave({ camp: st.camp }); st.contact = null; st.msg = null; reset(); kpis(); drawMain(); drawRes(); loadQueue();
  };
  $("#tsAuto").onchange = (e) => tsSave({ auto: e.target.checked });
  tsSave({ camp: st.camp });

  // phím tắt
  const onKey = (e) => {
    if (!$("#tsRes") || !st.contact || $("#modal:not(.hidden)")) return;
    const typing = ["INPUT", "TEXTAREA", "SELECT"].includes(document.activeElement?.tagName);
    if (e.key === "Enter" && (e.ctrlKey || e.metaKey) && st.outcome) { e.preventDefault(); $("#tsSave")?.click(); return; }
    if (typing || e.ctrlKey || e.metaKey || e.altKey) return;
    const i = +e.key;
    if (i >= 1 && i <= TS.outcomes.length) { keep(); st.outcome = TS.outcomes[i - 1].code; drawRes(); }
  };
  document.removeEventListener("keydown", TS.onKey || (() => {}));
  TS.onKey = onKey;
  document.addEventListener("keydown", onKey);

  // mở sẵn một số (từ Lịch gọi lại)
  if (params.get("open")) { try { const r = await api("POST", `/telesale/contacts/${+params.get("open")}/open`); st.contact = r.contact; st.camp = r.contact.campaign_id; $("#tsCamp").value = st.camp; } catch (e) { fail(e); } }
  else if (st.contact && st.contact.campaign_id !== st.camp) st.contact = null;
  kpis(); drawMain(); drawRes(); loadQueue();
  S.timers.push(setInterval(() => { if ($("#tsQueue")) { loadQueue(); refreshMy(); } }, 30000));
}

/* ================================================================== CHIẾN DỊCH GỌI */
async function viewCampaigns(params) {
  if (params.get("new")) return campaignWizard();
  if (params.get("id")) return campaignDetail(+params.get("id"));
  const v = $("#view");
  const st = { status: tsSt().cstatus || "" };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Chiến dịch gọi</h1><p>Tạo chiến dịch, gắn data và nhân viên, đặt quy tắc gọi lại — theo dõi tiến độ và kết quả</p></div>
    <div class="row" style="gap:8px">${isManager() ? `<a class="btn" href="#/tsdata">${icon("upload", "sm")}Kho data</a><button class="btn primary" id="cNew">${icon("plus", "sm")}Tạo chiến dịch</button>` : ""}</div></div>
    <div id="cBody"><div class="card"><div class="empty">Đang tải...</div></div></div>`;
  $("#cNew")?.addEventListener("click", () => { location.hash = "#/campaigns?new=1"; });
  const load = async () => {
    const r = await api("GET", "/telesale/campaigns").catch(fail);
    if (!r || !$("#cBody")) return;
    const all = r.items, list = all.filter((c) => !st.status || c.status === st.status);
    const sum = (k) => all.filter((c) => c.status === "running").reduce((s, c) => s + (c.stats[k] || 0), 0);
    const k = (cls, ic, l, val, s) => `<div class="card kpi"><div class="ic ${cls}">${icon(ic)}</div><div><div class="l">${l}</div><div class="v">${val}</div>${s ? `<div class="s">${s}</div>` : ""}</div></div>`;
    const tabs = [["", "Tất cả", all.length], ...Object.entries(TS_STATUS).map(([s, l]) => [s, l, all.filter((c) => c.status === s).length])];
    $("#cBody").innerHTML = `<div class="grid kpis" style="margin-bottom:14px">
        ${k("c-sky", "target", "Chiến dịch đang chạy", all.filter((c) => c.status === "running").length, `${all.filter((c) => c.status === "paused").length} tạm dừng`)}
        ${k("c-violet", "users", "Data chưa gọi", tsNum(sum("fresh") + sum("assigned")), `trên ${tsNum(sum("total"))} số của chiến dịch đang chạy`)}
        ${k("c-green", "phone", "Cuộc gọi đã ghi kết quả", tsNum(sum("attempts")), `kết nối ${sum("attempts") ? Math.round((100 * sum("connected")) / sum("attempts")) : 0}%`)}
        ${k("c-amber", "star", "Quan tâm · Chốt đơn", `${tsNum(sum("interested"))} · ${tsNum(sum("won"))}`, `${tsNum(sum("callback"))} đang hẹn gọi lại`)}</div>
      <div class="card table-card"><div class="card-h ts-th"><div class="seg">${tabs.map(([s, l, n]) => `<button class="${st.status === s ? "on" : ""}" data-st="${s}">${l} <span class="n">${n}</span></button>`).join("")}</div></div>
      ${list.length ? `<div class="table-wrap"><table class="tbl"><thead><tr><th>Chiến dịch</th><th>Trạng thái</th><th>Thời gian</th><th>Nhân viên</th><th>Data</th><th>Đã gọi</th><th>Kết nối</th><th>Quan tâm / Chốt</th><th></th></tr></thead><tbody>
        ${list.map((c) => `<tr class="click" data-id="${c.id}"><td>${c.code ? `<span class="ts-code">${esc(c.code)}</span>` : ""}<b>${esc(c.name)}</b><div class="muted ts-sub">${esc(c.description || `Giờ gọi ${c.call_from}–${c.call_to} · gọi lại sau ${c.retry_minutes} phút, tối đa ${c.max_attempts} lần`)}</div></td>
          <td>${pill(TS_STATUS_PILL[c.status], TS_STATUS[c.status])}${c.status === "running" && c.window_error ? `<div class="muted ts-sub">${esc(c.window_error)}</div>` : ""}</td>
          <td class="t2">${c.start_date || c.end_date ? `${c.start_date ? fmtDate(c.start_date) : "…"} – ${c.end_date ? fmtDate(c.end_date) : "…"}` : "Liên tục"}</td>
          <td class="t2">${c.member_ids.length ? `${c.member_ids.length} người<div class="muted ts-sub ell" style="max-width:180px">${esc(c.member_names.join(", "))}</div>` : '<span style="color:var(--warn)">Chưa có</span>'}</td>
          <td>${tsNum(c.stats.total)}<div class="muted ts-sub">${tsNum(c.stats.fresh)} chưa giao</div></td>
          <td style="min-width:140px">${tsBar(c.stats.called_pct)}<small class="muted">${tsPct(c.stats.called_pct)} · ${tsNum(c.stats.attempts)} cuộc</small></td>
          <td>${c.stats.attempts ? tsPct(c.stats.connect_rate) : "—"}</td>
          <td><b>${tsNum(c.stats.interested)}</b> · <b style="color:var(--ok)">${tsNum(c.stats.won)}</b></td>
          <td style="white-space:nowrap">${isManager() ? (c.status === "running" ? `<button class="btn sm" data-act="paused" data-cid="${c.id}">Tạm dừng</button>` : c.status !== "ended" ? `<button class="btn sm primary" data-act="running" data-cid="${c.id}">Chạy</button>` : "") : ""}</td></tr>`).join("")}</tbody></table></div>`
        : `<div class="empty">${all.length ? "Không có chiến dịch ở trạng thái này." : isManager() ? 'Chưa có chiến dịch nào — bấm <b>Tạo chiến dịch</b> để bắt đầu.' : "Bạn chưa tham gia chiến dịch nào."}</div>`}</div>`;
    $$("[data-st]", v).forEach((b) => (b.onclick = () => { st.status = b.dataset.st; tsSave({ cstatus: st.status }); load(); }));
    $$("tr[data-id]", v).forEach((tr) => (tr.onclick = (e) => { if (e.target.closest("button")) return; location.hash = `#/campaigns?id=${tr.dataset.id}`; }));
    $$("[data-act]", v).forEach((b) => (b.onclick = () => busy(b, async () => { await api("PUT", `/telesale/campaigns/${b.dataset.cid}`, { status: b.dataset.act }); toast(b.dataset.act === "running" ? "Chiến dịch đã chạy" : "Đã tạm dừng"); load(); tsBadge(); })));
  };
  await load();
}

function campaignForm(c, done) {
  c = c || { status: "draft", max_attempts: 3, retry_minutes: 120, reclaim_days: 3, daily_cap: 0, call_from: "08:00", call_to: "20:00", member_ids: [], skip_sunday: false };
  const users = tsUsers();
  const m = openModal(`<form id="cform"><div class="m-head"><h2>${c.id ? "Sửa chiến dịch" : "Tạo chiến dịch gọi"}</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="m-body"><div class="form">
      <label class="full">Tên chiến dịch <span style="color:var(--bad)">*</span><input name="name" required maxlength="200" value="${esc(c.name || "")}" placeholder="VD: Tri ân khách hàng – Gói bảo dưỡng 2027"></label>
      <label class="full">Mô tả / mục tiêu<input name="description" maxlength="1000" value="${esc(c.description || "")}" placeholder="Sản phẩm, ưu đãi, đối tượng khách"></label>
      <label>Trạng thái<select name="status">${opts(TS_STATUS, c.status)}</select></label>
      <label>Gọi lại khi không nghe máy sau (phút)<input name="retry_minutes" type="number" min="5" max="10080" value="${c.retry_minutes}"></label>
      <label>Ngày bắt đầu<input name="start_date" type="date" value="${esc(c.start_date || "")}"></label>
      <label>Ngày kết thúc<input name="end_date" type="date" value="${esc(c.end_date || "")}"></label>
      <label>Giờ được gọi — từ<input name="call_from" type="time" value="${esc(c.call_from)}"></label>
      <label>đến<input name="call_to" type="time" value="${esc(c.call_to)}"></label>
      <label>Số lần gọi tối đa (không nghe / máy bận)<input name="max_attempts" type="number" min="1" max="20" value="${c.max_attempts}"></label>
      <label>Thu hồi data chưa gọi sau (ngày, 0 = không)<input name="reclaim_days" type="number" min="0" max="365" value="${c.reclaim_days}"></label>
      <label>Data mới tối đa mỗi người/ngày (0 = không giới hạn)<input name="daily_cap" type="number" min="0" max="5000" value="${c.daily_cap}"></label>
      <label class="ts-chk"><input type="checkbox" name="skip_sunday" ${c.skip_sunday ? "checked" : ""}> Không gọi Chủ nhật</label>
      <div class="full"><div class="ts-lbl">Nhân viên tham gia <span class="muted">(${users.length} người)</span> <a href="javascript:void 0" id="mAll">Chọn tất cả</a> · <a href="javascript:void 0" id="mNone">Bỏ chọn</a></div>
        <div class="mon-search" style="margin:6px 0">${icon("search", "sm")}<input id="mQ" placeholder="Tìm nhân viên, nhóm…"></div>
        <div class="ts-members">${users.map((u) => `<label data-n="${esc((u.name + " " + ((S.teams || []).find((t) => t.id === u.team_id)?.name || "")).toLowerCase())}"><input type="checkbox" name="mem" value="${u.id}" ${c.member_ids.includes(u.id) ? "checked" : ""}>${avatar(u.name, null, "sm")}<span class="ell">${esc(u.name)}</span><small class="muted">${esc(LABELS.role[u.role] || "")}</small></label>`).join("")}</div></div>
      <label class="full">Kịch bản gọi <span class="muted">— mỗi bước cách nhau một dòng trống; nhân viên thấy khi gọi</span>
        <textarea name="script" rows="8" placeholder="Chào anh/chị..., em gọi từ...&#10;&#10;Giới thiệu ưu đãi...&#10;&#10;Nếu khách nói 'để suy nghĩ': ...&#10;&#10;Chốt: xác nhận gói, địa chỉ...">${esc(c.script || "")}</textarea></label>
    </div></div>
    <div class="m-foot">${c.id ? '<button type="button" class="btn danger" id="cDel" style="margin-right:auto">Xóa</button>' : ""}<button type="button" class="btn" data-close>Hủy</button><button class="btn primary">Lưu</button></div></form>`, true);
  $("#mQ", m).oninput = (e) => { const q = e.target.value.trim().toLowerCase(); $$(".ts-members label", m).forEach((l) => l.classList.toggle("hidden", !!q && !l.dataset.n.includes(q))); };
  $("#mAll", m).onclick = () => $$(".ts-members label:not(.hidden) input", m).forEach((i) => (i.checked = true));
  $("#mNone", m).onclick = () => $$(".ts-members input", m).forEach((i) => (i.checked = false));
  $("#cDel", m)?.addEventListener("click", (e) => {
    if (!confirm(`Xóa chiến dịch «${c.name}» cùng toàn bộ data và kết quả gọi? Thao tác không thể hoàn tác.`)) return;
    busy(e.currentTarget, async () => { await api("DELETE", `/telesale/campaigns/${c.id}`); closeModal(); toast("Đã xóa chiến dịch"); location.hash = "#/campaigns"; });
  });
  $("#cform", m).onsubmit = (e) => {
    e.preventDefault();
    const f = e.target.elements;
    const data = {
      name: f.name.value, description: f.description.value, status: f.status.value, start_date: f.start_date.value || null, end_date: f.end_date.value || null,
      call_from: f.call_from.value, call_to: f.call_to.value, max_attempts: +f.max_attempts.value, retry_minutes: +f.retry_minutes.value,
      reclaim_days: +f.reclaim_days.value, daily_cap: +f.daily_cap.value, skip_sunday: f.skip_sunday.checked, script: f.script.value,
      member_ids: $$("input[name=mem]:checked", m).map((i) => +i.value),
    };
    busy(e.submitter, async () => {
      const r = c.id ? await api("PUT", `/telesale/campaigns/${c.id}`, data) : await api("POST", "/telesale/campaigns", data);
      closeModal(); toast(c.id ? "Đã lưu chiến dịch" : "Đã tạo chiến dịch — tiếp theo hãy nhập data"); tsBadge();
      done ? done(r) : null;
      if (!c.id) location.hash = `#/tsdata?c=${r.id}`;
    });
  };
}

async function campaignDetail(id) {
  const v = $("#view");
  let c;
  try { c = await api("GET", `/telesale/campaigns/${id}`); } catch (e) { v.innerHTML = `<div class="card"><div class="empty">${esc(e.message)}</div></div>`; return; }
  const s = c.stats;
  const k = (cls, ic, l, val, sub) => `<div class="card kpi"><div class="ic ${cls}">${icon(ic)}</div><div><div class="l">${l}</div><div class="v">${val}</div>${sub ? `<div class="s">${sub}</div>` : ""}</div></div>`;
  const res = TS.outcomes.length ? TS.outcomes : (await api("GET", "/telesale/outcomes").catch(() => []));
  TS.outcomes = res;
  const maxR = Math.max(1, ...Object.values(s.results || {}));
  const states = [["fresh", "Chưa giao", "unassigned"], ["assigned", "Đã giao, chưa gọi", "assigned"], ["retry", "Gọi lại tự động", "retry"], ["callback", "Hẹn gọi lại", "callback"], ["done", "Đã xong", "done"], ["dnc", "Không gọi", "dnc"]];
  v.innerHTML = `<div class="page-head"><div class="titles"><a href="#/campaigns" class="muted ts-back">${icon("left", "sm")}Chiến dịch gọi</a><h1>${c.code ? `<span class="ts-code lg">${esc(c.code)}</span>` : ""}${esc(c.name)} ${pill(TS_STATUS_PILL[c.status], TS_STATUS[c.status])}</h1><p>${esc(c.description || "")}${c.window_error && c.status === "running" ? ` <span style="color:var(--bad)">· ${esc(c.window_error)}</span>` : ""}</p></div>
    <div class="row" style="gap:8px;flex-wrap:wrap">${c.status === "running" ? `<a class="btn primary" href="#/dial?c=${c.id}">${icon("phone", "sm")}Gọi tiếp</a>` : ""}
    ${isManager() ? `<a class="btn" href="#/tsdata?c=${c.id}">${icon("upload", "sm")}Data &amp; phân bổ</a>${c.status === "running" ? '<button class="btn" data-st="paused">Tạm dừng</button>' : c.status !== "ended" ? '<button class="btn" data-st="running">Chạy chiến dịch</button>' : ""}<button class="btn" id="cEdit">${icon("edit", "sm")}Sửa</button>` : ""}</div></div>
    <div class="grid kpis" style="margin-bottom:14px">
      ${k("c-sky", "users", "Tổng data", tsNum(s.total), `${tsPct(s.called_pct)} đã gọi · ${tsPct(s.progress)} hoàn tất`)}
      ${k("c-green", "phone", "Cuộc gọi đã ghi", tsNum(s.attempts), `kết nối ${tsPct(s.connect_rate)}`)}
      ${k("c-amber", "star", "Quan tâm", tsNum(s.interested), `${tsNum(s.callback)} đang hẹn gọi lại`)}
      ${k("c-violet", "check", "Chốt đơn", tsNum(s.won), s.touched ? `${Math.round((1000 * s.won) / s.touched) / 10}% số đã gọi` : "")}</div>
    <div class="ts-two">
      <div class="card ts-pad"><h3>Tình trạng data</h3><div class="ts-states">${states.map(([key, l, f]) => `<a href="#/tsdata?c=${c.id}&state=${f}" class="ts-state"><b>${tsNum(s[key])}</b><span>${l}</span>${tsBar(s.total ? (100 * s[key]) / s.total : 0, "thin")}</a>`).join("")}</div>
        <h3 style="margin-top:18px">Kết quả cuộc gọi</h3>
        <div class="ts-funnel">${res.map((o) => `<div><span>${esc(o.label)}</span><i class="k-${o.kind}" style="width:${s.results[o.code] ? Math.max(2, (100 * s.results[o.code]) / maxR) : 0}%"></i><b>${tsNum(s.results[o.code] || 0)}</b></div>`).join("")}</div></div>
      <div class="card ts-pad"><h3>Quy tắc chiến dịch</h3><dl class="kv" style="margin:0">
        <dt>Thời gian</dt><dd>${c.start_date || c.end_date ? `${c.start_date ? fmtDate(c.start_date) : "…"} – ${c.end_date ? fmtDate(c.end_date) : "…"}` : "Liên tục"}</dd>
        <dt>Giờ được gọi</dt><dd>${esc(c.call_from)} – ${esc(c.call_to)}${c.skip_sunday ? " · trừ Chủ nhật" : ""}</dd>
        <dt>Không nghe máy</dt><dd>Gọi lại sau ${c.retry_minutes} phút, tối đa ${c.max_attempts} lần</dd>
        <dt>Thu hồi data</dt><dd>${c.reclaim_days ? `Sau ${c.reclaim_days} ngày chưa gọi → trả về kho chung` : "Không tự thu hồi"}</dd>
        <dt>Giới hạn nhận</dt><dd>${c.daily_cap ? `${c.daily_cap} data mới/người/ngày` : "Không giới hạn"}</dd>
        <dt>Nhân viên</dt><dd>${c.member_names.length ? esc(c.member_names.join(", ")) : '<span style="color:var(--warn)">Chưa có — thêm trong Sửa</span>'}</dd>
        <dt>Kịch bản</dt><dd>${c.script ? `${c.script.split(/\n\s*\n/).filter((x) => x.trim()).length} bước` : '<span class="muted">Chưa có</span>'}</dd></dl></div></div>
    <div class="card table-card" style="margin-top:14px"><div class="card-h"><h2>Nhân viên</h2></div><div class="table-wrap"><table class="tbl"><thead><tr><th>Nhân viên</th><th>Đang giữ (chưa gọi)</th><th>Đang theo dõi</th><th>Đã xong</th><th>Cuộc gọi</th><th>Hôm nay</th><th>Kết nối</th><th>Chốt đơn</th><th>Đàm thoại</th></tr></thead><tbody>
      ${c.agents.length ? c.agents.map((a) => `<tr><td><div class="cell-main">${avatar(a.agent_name || "?", null, "sm")}<span>${esc(a.agent_name || "—")}${a.member ? "" : ' <small class="muted">(ngoài chiến dịch)</small>'}</span></div></td><td>${tsNum(a.held)}</td><td>${tsNum(a.pending)}</td><td>${tsNum(a.done)}</td><td><b>${tsNum(a.attempts)}</b></td><td>${tsNum(a.today)}</td><td>${a.attempts ? Math.round((100 * a.connected) / a.attempts) + "%" : "—"}</td><td style="color:var(--ok)"><b>${tsNum(a.won)}</b></td><td>${dur(a.talk_sec)}</td></tr>`).join("") : '<tr><td colspan="9" class="muted">Chưa có nhân viên.</td></tr>'}</tbody></table></div></div>`;
  $("#cEdit")?.addEventListener("click", () => campaignForm(c, () => campaignDetail(id)));
  $$("[data-st]", v).forEach((b) => (b.onclick = () => busy(b, async () => { await api("PUT", `/telesale/campaigns/${id}`, { status: b.dataset.st }); tsBadge(); campaignDetail(id); })));
}

/* ================================================================== KHO DATA & PHÂN BỔ */
function tsParseTable(text) {
  text = text.replace(/^\uFEFF/, "").replace(/\r\n?/g, "\n").trim();
  if (!text) return [];
  const first = text.split("\n")[0];
  const sep = first.includes("\t") ? "\t" : (first.match(/;/g) || []).length > (first.match(/,/g) || []).length ? ";" : ",";
  const rows = [];
  let row = [], cur = "", q = false;
  for (let i = 0; i < text.length; i++) {
    const ch = text[i];
    if (q) { if (ch === '"') { if (text[i + 1] === '"') { cur += '"'; i++; } else q = false; } else cur += ch; }
    else if (ch === '"' && cur === "") q = true;
    else if (ch === sep) { row.push(cur); cur = ""; }
    else if (ch === "\n") { row.push(cur); rows.push(row); row = []; cur = ""; }
    else cur += ch;
  }
  row.push(cur); rows.push(row);
  return rows.filter((r) => r.some((x) => x.trim()));
}
/* ------------------------------------------------------------ nhập danh sách khách: đọc tệp → ghép cột → kiểm tra → phân bổ */
const TS_TARGETS = { "": "— Bỏ qua cột này —", external_id: "Mã khách hàng (CIF / mã HĐ)", name: "Họ tên khách hàng", phone: "Số điện thoại chính *", phone2: "Số điện thoại phụ", email: "Email", agent: "Nhân viên phụ trách (email / tên)", info: "Ghi chú", source: "Nguồn data", data: "Trường thông tin thêm (giữ tên cột)" };
const TS_DETECT = [
  ["phone2", /(sđt|sdt|số|so|điện\s*thoại|dien\s*thoai|phone|mobile|di\s*động)\s*(2|phụ|phu|khác|khac|thứ\s*2)|số\s*phụ|phone\s*2/i],
  ["agent", /(nhân\s*viên|nhan\s*vien|phụ\s*trách|phu\s*trach|agent|telesale|người\s*gọi|nguoi\s*goi|^rm$|cán\s*bộ|can\s*bo|sale\s*owner|owner)/i],
  ["external_id", /(mã\s*(kh|khách|khach|hợp\s*đồng|hd|hđ)|ma\s*(kh|khach)|cif|customer\s*(id|code|no)|id\s*khách|contract|số\s*hợp\s*đồng|so\s*hop\s*dong|^id$|^mã$)/i],
  ["phone", /(sđt|sdt|điện\s*thoại|dien\s*thoai|phone|mobile|di\s*động|di\s*dong|^số\s*đt|^tel)/i],
  ["email", /e-?mail/i],
  ["name", /(họ\s*(và\s*)?tên|ho\s*(va\s*)?ten|^tên|^ten|full\s*name|^name|khách\s*hàng$|khach\s*hang$|tên\s*khách|ten\s*khach)/i],
  ["source", /(nguồn|nguon|source|kênh\s*data)/i],
  ["info", /(ghi\s*chú|ghi\s*chu|^note|mô\s*tả|mo\s*ta|lưu\s*ý)/i],
];
const tsPhoneLike = (v) => String(v || "").replace(/\D/g, "").length >= 9 && /^\+?[\d\s.\-()]+(e\+?\d+)?$/i.test(String(v || "").trim());

/** Đọc tệp CSV/TSV (trên trình duyệt) hoặc Excel .xlsx (máy chủ đọc) → mảng dòng. */
async function tsReadFile(f) {
  if (/\.xlsx$/i.test(f.name)) {
    const fd = new FormData(); fd.append("file", f);
    const r = await api("POST", "/telesale/parse-file", fd, true);
    return r.rows;
  }
  if (/\.xls$/i.test(f.name)) throw new Error("Tệp .xls (Excel 97-2003) chưa hỗ trợ — mở bằng Excel và lưu lại dạng .xlsx hoặc CSV UTF-8");
  const buf = await f.arrayBuffer();
  let txt = new TextDecoder("utf-8").decode(buf);
  if (txt.includes("\uFFFD")) txt = new TextDecoder("windows-1258").decode(buf);
  return tsParseTable(txt);
}

/** Từ bảng thô → cấu hình ghép cột tự động. */
function tsAutoMap(table) {
  const head = table[0] || [];
  const hasHeader = !head.some(tsPhoneLike) && table.length > 1;
  const used = new Set();
  const map = head.map((h, i) => {
    if (hasHeader) {
      for (const [k, re] of TS_DETECT) if (!used.has(k) && re.test(String(h).trim())) { used.add(k); return k; }
      return String(h).trim() ? "data" : "";
    }
    return "";
  });
  if (!map.includes("phone")) { // không có tiêu đề: tìm cột toàn số điện thoại
    const body = hasHeader ? table.slice(1, 30) : table.slice(0, 30);
    const idx = head.findIndex((_, i) => map[i] !== "phone2" && body.filter((r) => tsPhoneLike(r[i])).length >= Math.max(1, Math.ceil(body.length * 0.6)));
    if (idx >= 0) map[idx] = "phone";
  }
  if (!hasHeader && !map.includes("name")) { const i = head.findIndex((v, k) => map[k] === "" && /[a-zà-ỹ]/i.test(v)); if (i >= 0) map[i] = "name"; }
  return { hasHeader, map };
}

function tsBuildRows(table, cfg) {
  const head = table[0] || [];
  const label = (i) => (cfg.hasHeader ? String(head[i]).trim() : `Cột ${i + 1}`) || `Cột ${i + 1}`;
  const body = cfg.hasHeader ? table.slice(1) : table;
  return body.map((r, n) => {
    const o = { line: n + (cfg.hasHeader ? 2 : 1), data: {} };
    cfg.map.forEach((t, i) => {
      const v = String(r[i] ?? "").trim();
      if (!t || !v) return;
      if (t === "data") o.data[label(i)] = v; else if (!o[t]) o[t] = v;
    });
    return o;
  });
}
const tsFieldsOf = (table, cfg) => cfg.map.map((t, i) => (t === "data" ? (cfg.hasHeader ? String(table[0][i]).trim() : `Cột ${i + 1}`) : null)).filter(Boolean);

function tsTemplate() {
  const rows = [
    ["Mã KH", "Họ tên", "Số điện thoại", "Số điện thoại 2", "Email", "Nhân viên phụ trách", "Ghi chú", "Sản phẩm hiện có", "Hạn mức đề xuất (VNĐ)", "Ngày đáo hạn"],
    ["KH000123", "Nguyễn Văn An", "0901234567", "0281234567", "an.nguyen@email.com", "nhanvien1@congty.vn", "Khách VIP, ưu tiên gọi sáng", "Thẻ tín dụng Classic", "50000000", "31/12/2026"],
    ["KH000124", "Trần Thị Bình", "0912345678", "", "", "nhanvien2@congty.vn", "", "Tiết kiệm 12 tháng", "120000000", "15/01/2027"],
  ];
  const csv = "\uFEFF" + rows.map((r) => r.map((x) => (/[",\n]/.test(x) ? `"${x.replace(/"/g, '""')}"` : x)).join(",")).join("\r\n");
  const a = document.createElement("a");
  a.href = URL.createObjectURL(new Blob([csv], { type: "text/csv;charset=utf-8" }));
  a.download = "mau-danh-sach-khach-hang.csv"; a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 2000);
}
function tsIssuesCsv(issues) {
  const csv = "\uFEFF" + [["Dòng", "Họ tên", "Số điện thoại", "Lý do"], ...issues.map((x) => [x.line, x.name || "", x.phone || "", x.reason])]
    .map((r) => r.map((v) => `"${String(v).replace(/"/g, '""')}"`).join(",")).join("\r\n");
  const a = document.createElement("a");
  a.href = URL.createObjectURL(new Blob([csv], { type: "text/csv;charset=utf-8" }));
  a.download = "dong-loi-khi-nhap.csv"; a.click();
}

/** Khối "chọn tệp + ghép cột + kết quả kiểm tra". st: { table, cfg, fname, check, source } — onChange() khi dữ liệu đổi. */
function tsUploader(el, st, onChange, uo = {}) {
  const draw = () => {
    if (!st.table) {
      el.innerHTML = `<label class="ts-drop" id="uDrop">${icon("upload")}<b>Kéo thả tệp vào đây hoặc bấm để chọn</b><span>Excel (.xlsx) hoặc CSV / TSV · tối đa 50.000 dòng · 25 MB</span><input type="file" id="uFile" accept=".csv,.tsv,.txt,.xlsx,.xls" hidden></label>
        <div class="ts-drop-foot"><button type="button" class="btn sm" id="uTpl">${icon("download", "sm")}Tải tệp mẫu CSV</button><button type="button" class="btn sm" id="uPasteBtn">Dán từ Excel / Google Sheets</button><span class="muted">Mỗi dòng một khách; cột bắt buộc: số điện thoại. Các cột khác (CIF, sản phẩm, hạn mức...) hiển thị cho nhân viên khi gọi.</span></div>
        <textarea id="uPaste" class="hidden" rows="6" placeholder="Dán bảng (gồm dòng tiêu đề) rồi bấm ra ngoài"></textarea>`;
      const inp = $("#uFile", el), drop = $("#uDrop", el);
      const take = async (f) => {
        if (!f) return;
        drop.classList.add("busy"); drop.querySelector("b").textContent = `Đang đọc ${f.name}…`;
        try { const t = await tsReadFile(f); if (!t.length) throw new Error("Tệp không có dữ liệu"); st.table = t; st.fname = f.name; st.cfg = tsAutoMap(t); st.check = null; draw(); onChange(); }
        catch (e) { fail(e); draw(); }
      };
      inp.onchange = () => take(inp.files[0]);
      drop.ondragover = (e) => { e.preventDefault(); drop.classList.add("over"); };
      drop.ondragleave = () => drop.classList.remove("over");
      drop.ondrop = (e) => { e.preventDefault(); drop.classList.remove("over"); take(e.dataTransfer.files[0]); };
      $("#uTpl", el).onclick = tsTemplate;
      $("#uPasteBtn", el).onclick = () => { const t = $("#uPaste", el); t.classList.toggle("hidden"); t.focus(); };
      $("#uPaste", el).onchange = (e) => { const t = tsParseTable(e.target.value); if (!t.length) return; st.table = t; st.fname = "Dữ liệu dán"; st.cfg = tsAutoMap(t); st.check = null; draw(); onChange(); };
      return;
    }
    const { table, cfg } = st;
    const head = table[0];
    const body = cfg.hasHeader ? table.slice(1) : table;
    const sample = (i) => body.slice(0, 3).map((r) => r[i]).filter((x) => x != null && String(x).trim() !== "").slice(0, 2).map((x) => esc(String(x).slice(0, 40))).join(" · ");
    const ch = st.check;
    const card = (n, l, cls = "", hint = "") => `<div class="ts-vc ${cls}" title="${esc(hint)}"><b>${tsNum(n)}</b><span>${l}</span></div>`;
    el.innerHTML = `<div class="ts-file"><span class="ts-fic">${icon("note", "sm")}</span><div class="grow"><b>${esc(st.fname || "")}</b><small class="muted">${tsNum(body.length)} dòng dữ liệu · ${head.length} cột</small></div>
        <label class="ts-chk2"><input type="checkbox" id="uHdr" ${cfg.hasHeader ? "checked" : ""}> Dòng đầu là tiêu đề</label><button type="button" class="btn sm" id="uReset">Chọn tệp khác</button></div>
      <div class="ts-map"><div class="ts-map-h"><span>Cột trong tệp</span><span>Dữ liệu mẫu</span><span>Ghép vào trường</span></div>
        ${head.map((h, i) => `<div class="ts-map-r ${cfg.map[i] ? "" : "off"}"><b class="ell">${esc(cfg.hasHeader ? h : `Cột ${i + 1}`)}</b><span class="muted ell">${sample(i) || "—"}</span><select data-map="${i}">${opts(TS_TARGETS, cfg.map[i])}</select></div>`).join("")}</div>
      ${!cfg.map.includes("phone") ? `<div class="ts-alert bad">${icon("info", "sm")}Chưa có cột <b>Số điện thoại chính</b> — chọn ở cột "Ghép vào trường".</div>` : ""}
      <div class="ts-check">${!ch ? '<div class="muted ts-checking">Đang kiểm tra dữ liệu…</div>' : `
        <div class="ts-vcs">${card(ch.total, "dòng trong tệp")}${card(ch.valid, "hợp lệ, sẽ nhập", "ok")}${card(ch.invalid, "số sai / thiếu", ch.invalid ? "bad" : "")}${card(ch.duplicate_in_file, "trùng trong tệp", ch.duplicate_in_file ? "warn" : "")}${uo.campaign ? card(ch.duplicate_in_campaign, "đã có trong chiến dịch", ch.duplicate_in_campaign ? "warn" : "") : ""}${card(ch.dnc, "danh sách không gọi", ch.dnc ? "bad" : "")}${card(ch.linked, "đã có hồ sơ CRM", "info", "Sẽ nối với hồ sơ khách hàng / khách tiềm năng có cùng số")}${card(ch.in_other_campaigns, "đang ở chiến dịch khác", ch.in_other_campaigns ? "warn" : "", "Số này đang chờ gọi trong một chiến dịch đang chạy khác — vẫn được nhập")}</div>
        ${ch.issues.length ? `<details class="ts-issues"><summary>${icon("info", "sm")}${tsNum(ch.total - ch.valid)} dòng bị bỏ qua — xem chi tiết <button type="button" class="btn sm" id="uIss">${icon("download", "sm")}Tải danh sách lỗi</button></summary>
          <div class="table-wrap" style="max-height:220px"><table class="tbl"><thead><tr><th>Dòng</th><th>Họ tên</th><th>Số điện thoại</th><th>Lý do</th></tr></thead><tbody>${ch.issues.slice(0, 100).map((x) => `<tr><td>${x.line}</td><td>${esc(x.name || "")}</td><td>${esc(x.phone || "")}</td><td style="color:var(--bad)">${esc(x.reason)}</td></tr>`).join("")}</tbody></table></div></details>` : '<div class="ts-alert ok">' + icon("check", "sm") + "Dữ liệu hợp lệ, không có dòng lỗi.</div>"}`}</div>`;
    $$("[data-map]", el).forEach((s) => (s.onchange = () => {
      const t = s.value, i = +s.dataset.map;
      if (t && t !== "data") cfg.map = cfg.map.map((x, k) => (x === t && k !== i ? (cfg.hasHeader ? "data" : "") : x)); // mỗi trường một cột
      cfg.map[i] = t; st.check = null; draw(); onChange();
    }));
    $("#uHdr", el).onchange = (e) => {
      cfg.hasHeader = e.target.checked;
      cfg.map = cfg.map.map((t, i) => (e.target.checked ? (t || (String(head[i]).trim() ? "data" : "")) : t === "data" ? "" : t));
      st.check = null; draw(); onChange();
    };
    $("#uReset", el).onclick = () => { st.table = st.cfg = st.check = null; draw(); onChange(); };
    $("#uIss", el)?.addEventListener("click", (e) => { e.preventDefault(); tsIssuesCsv(ch.issues); });
  };
  draw();
  return draw;
}

/** Khối phân bổ. st.alloc: { mode, agents:[ids], quotas:{id:n} } */
function tsAllocator(el, st, members, onChange) {
  const users = tsUsers();
  const teams = S.teams || [];
  st.alloc ||= { mode: "even", agents: members.slice(), quotas: {} };
  const a = st.alloc;
  const hasCol = st.cfg?.map?.includes("agent");
  const valid = st.check?.valid ?? 0;
  const draw = () => {
    const q = (a.q || "").toLowerCase();
    const sumQ = a.agents.reduce((s, id) => s + (+a.quotas[id] || 0), 0);
    const modes = [
      ["even", "Chia đều", "Chia vòng lần lượt cho các nhân viên đã chọn — người đang giữ ít data được chia trước"],
      ["quota", "Theo số lượng", "Nhập số lượng data cho từng nhân viên; phần còn lại vào kho chung"],
      ["column", "Theo cột trong tệp", hasCol ? "Giao theo cột «Nhân viên phụ trách» (email hoặc tên) — phù hợp danh sách RM/cán bộ quản lý" : "Cần ghép một cột vào trường «Nhân viên phụ trách» ở bước Danh sách khách hàng"],
      ["pool", "Kho chung", "Không giao trước — nhân viên tự nhận số tiếp theo khi bấm Gọi tiếp (phù hợp đội gọi đồng loạt)"],
    ];
    el.innerHTML = `<div class="ts-modes">${modes.map(([k, l, d]) => `<label class="ts-mode ${a.mode === k ? "on" : ""} ${k === "column" && !hasCol ? "dis" : ""}"><input type="radio" name="amode" value="${k}" ${a.mode === k ? "checked" : ""} ${k === "column" && !hasCol ? "disabled" : ""}><b>${l}</b><span>${d}</span></label>`).join("")}</div>
      <div class="ts-agbox"><div class="ts-agbar"><div class="ts-lbl">Nhân viên thực hiện <span class="muted">(${a.agents.length} đã chọn)</span></div>
          <div class="ts-agtools">${teams.length ? `<select id="aTeam"><option value="">+ Thêm cả nhóm…</option>${teams.map((t) => `<option value="${t.id}">${esc(t.name)}</option>`).join("")}</select>` : ""}<div class="mon-search" style="width:200px">${icon("search", "sm")}<input id="aQ" placeholder="Tìm nhân viên…" value="${esc(a.q || "")}"></div>
          <button type="button" class="btn sm" id="aAll">Chọn tất cả</button><button type="button" class="btn sm" id="aNone">Bỏ chọn</button></div></div>
        <div class="ts-aglist">${users.filter((u) => !q || u.name.toLowerCase().includes(q) || (u.email || "").toLowerCase().includes(q)).map((u) => {
          const on = a.agents.includes(u.id);
          const pv = st.check?.allocation?.find((x) => x.agent_id === u.id)?.count;
          return `<label class="ts-agrow ${on ? "on" : ""}"><input type="checkbox" data-ag="${u.id}" ${on ? "checked" : ""}>${avatar(u.name, null, "sm")}<span class="grow"><b class="ell">${esc(u.name)}</b><small class="muted ell">${esc(teams.find((t) => t.id === u.team_id)?.name || LABELS.role[u.role] || "")}</small></span>
            ${a.mode === "quota" && on ? `<input type="number" min="0" class="ts-qin" data-qt="${u.id}" value="${a.quotas[u.id] ?? ""}" placeholder="0">` : on && pv != null && a.mode !== "pool" ? `<em>${tsNum(pv)} số</em>` : ""}</label>`;
        }).join("")}</div></div>
      <div class="ts-allocsum">${a.mode === "pool" ? `${icon("info", "sm")}<span><b>${tsNum(valid)}</b> số vào kho chung. ${a.agents.length ? `${a.agents.length} nhân viên được tham gia và tự nhận số khi gọi.` : '<b style="color:var(--warn)">Chưa chọn nhân viên tham gia.</b>'}</span>`
        : a.mode === "quota" ? `${icon("info", "sm")}<span>Đã phân <b>${tsNum(Math.min(sumQ, valid))}</b> / ${tsNum(valid)} số${sumQ > valid ? ` <b style="color:var(--warn)">(vượt ${tsNum(sumQ - valid)} — người cuối nhận ít hơn)</b>` : valid - sumQ > 0 ? ` · <b>${tsNum(valid - sumQ)}</b> số vào kho chung` : ""} <a href="javascript:void 0" id="aEven">Chia đều vào ô số lượng</a></span>`
        : st.check ? `${icon("check", "sm")}<span>${st.check.allocation.length ? `Giao cho <b>${st.check.allocation.length}</b> nhân viên: ${st.check.allocation.slice(0, 6).map((x) => `${esc(x.agent_name || "")} <b>${tsNum(x.count)}</b>`).join(" · ")}${st.check.allocation.length > 6 ? " …" : ""}` : "Chưa giao cho ai"}${st.check.pool ? ` · <b>${tsNum(st.check.pool)}</b> số vào kho chung` : ""}${st.check.unmatched_agents ? ` · <b style="color:var(--warn)">${tsNum(st.check.unmatched_agents)} dòng không khớp nhân viên nào</b> (vào kho chung)` : ""}</span>` : "Đang tính phân bổ…"}</div>`;
    $$("input[name=amode]", el).forEach((r) => (r.onchange = () => { a.mode = r.value; draw(); onChange(); }));
    $$("[data-ag]", el).forEach((c) => (c.onchange = () => { const id = +c.dataset.ag; a.agents = c.checked ? [...new Set([...a.agents, id])] : a.agents.filter((x) => x !== id); draw(); onChange(); }));
    $$("[data-qt]", el).forEach((i) => { i.onclick = (e) => e.preventDefault(); i.onmousedown = (e) => e.stopPropagation(); i.onchange = () => { a.quotas[i.dataset.qt] = Math.max(0, +i.value || 0); draw(); onChange(); }; });
    $("#aQ", el).oninput = (e) => { a.q = e.target.value; clearTimeout(a.t); a.t = setTimeout(() => { draw(); const n = $("#aQ", el); n.focus(); n.setSelectionRange(n.value.length, n.value.length); }, 200); };
    $("#aAll", el).onclick = () => { a.agents = users.map((u) => u.id); draw(); onChange(); };
    $("#aNone", el).onclick = () => { a.agents = []; draw(); onChange(); };
    $("#aTeam", el)?.addEventListener("change", (e) => { const tid = +e.target.value; a.agents = [...new Set([...a.agents, ...users.filter((u) => u.team_id === tid).map((u) => u.id)])]; draw(); onChange(); });
    $("#aEven", el)?.addEventListener("click", () => { const n = a.agents.length; if (!n) return; const per = Math.floor(valid / n), rem = valid % n; a.agents.forEach((id, i) => (a.quotas[id] = per + (i < rem ? 1 : 0))); draw(); onChange(); });
  };
  draw();
  return draw;
}
const tsAllocBody = (st) => {
  const a = st.alloc || { mode: "pool", agents: [], quotas: {} };
  return { mode: a.mode, agent_ids: a.agents, quotas: a.mode === "quota" ? Object.fromEntries(a.agents.map((id) => [id, +a.quotas[id] || 0]).filter(([, n]) => n > 0)) : {} };
};

/* ------------------------------------------------------------ TRÌNH TẠO CHIẾN DỊCH (5 bước) */
async function campaignWizard() {
  const v = $("#view");
  if (!isManager()) { v.innerHTML = '<div class="card"><div class="empty">Chỉ quản lý hoặc trưởng nhóm được tạo chiến dịch.</div></div>'; return; }
  if (!S.teams) S.teams = await api("GET", "/teams").catch(() => []);
  const today = vnLocal(new Date()).slice(0, 10);
  const st = {
    step: 0, c: { name: "", description: "", start_date: today, end_date: "", call_from: "08:00", call_to: "20:00", skip_sunday: true, max_attempts: 3, retry_minutes: 120, reclaim_days: 3, daily_cap: 0, script: "" },
    table: null, cfg: null, check: null, fname: "", source: "", alloc: null, skipData: false,
  };
  const STEPS = ["Thông tin chiến dịch", "Danh sách khách hàng", "Phân bổ nhân viên", "Quy tắc gọi & kịch bản", "Xem lại & kích hoạt"];
  v.innerHTML = `<div class="page-head"><div class="titles"><a href="#/campaigns" class="muted ts-back">${icon("left", "sm")}Chiến dịch gọi</a><h1>Tạo chiến dịch gọi ra</h1><p>Thiết lập chiến dịch, nhập danh sách khách hàng, phân bổ cho nhân viên và kích hoạt</p></div></div>
    <div class="ts-wiz"><ol class="ts-steps" id="wSteps"></ol><div class="card ts-wbody"><div id="wBody"></div><div class="ts-wfoot" id="wFoot"></div></div></div>`;

  let checkT = 0;
  const runCheck = () => {
    clearTimeout(checkT);
    if (!st.table || !st.cfg?.map?.includes("phone")) { st.check = null; return; }
    checkT = setTimeout(async () => {
      const rows = tsBuildRows(st.table, st.cfg);
      try { st.check = await api("POST", "/telesale/validate", { rows, source: st.source || null, ...tsAllocBody(st) }); } catch (e) { fail(e); return; }
      if (st.step === 1 && st.redrawUp) st.redrawUp();
      if (st.step === 2 && st.redrawAl) st.redrawAl();
      drawFoot();
    }, 350);
  };
  const keepInfo = () => {
    const f = $("#wForm"); if (!f) return;
    const e = f.elements;
    for (const k of ["name", "description", "start_date", "end_date", "call_from", "call_to", "script", "source"]) if (e[k]) (k === "source" ? (st.source = e[k].value) : (st.c[k] = e[k].value));
    for (const k of ["max_attempts", "retry_minutes", "reclaim_days", "daily_cap"]) if (e[k]) st.c[k] = +e[k].value || 0;
    if (e.skip_sunday) st.c.skip_sunday = e.skip_sunday.checked;
  };
  const canNext = () => {
    if (st.step === 0) return st.c.name.trim().length > 0;
    if (st.step === 1) return st.skipData || (st.check && st.check.valid > 0);
    if (st.step === 2) return st.skipData ? st.alloc?.agents?.length > 0 || true : (st.alloc?.mode === "pool" || st.alloc?.mode === "column" || st.alloc?.agents?.length > 0);
    return true;
  };
  const drawSteps = () => {
    $("#wSteps").innerHTML = STEPS.map((l, i) => `<li class="${i === st.step ? "on" : i < st.step ? "done" : ""}" data-go="${i}"><b>${i < st.step ? "✓" : i + 1}</b><span>${l}</span></li>`).join("");
    $$("#wSteps li", v).forEach((li) => (li.onclick = () => { const i = +li.dataset.go; if (i < st.step) { keepInfo(); st.step = i; draw(); } }));
  };
  const drawFoot = () => {
    const last = st.step === STEPS.length - 1;
    $("#wFoot").innerHTML = `${st.step ? `<button class="btn" id="wBack">${icon("left", "sm")}Quay lại</button>` : `<a class="btn" href="#/campaigns">Hủy</a>`}<span class="grow"></span>
      ${last ? `<button class="btn" id="wDraft">Lưu bản nháp</button><button class="btn primary" id="wGo">${icon("play", "sm")}Kích hoạt chiến dịch</button>`
        : `${st.step === 1 && !st.table ? '<button class="btn" id="wSkip">Bỏ qua — nhập danh sách sau</button>' : ""}<button class="btn primary" id="wNext" ${canNext() ? "" : "disabled"}>Tiếp tục${icon("right", "sm")}</button>`}`;
    $("#wBack")?.addEventListener("click", () => { keepInfo(); st.step--; draw(); });
    $("#wNext")?.addEventListener("click", () => { keepInfo(); if (!canNext()) return; st.step++; draw(); });
    $("#wSkip")?.addEventListener("click", () => { st.skipData = true; st.step++; draw(); });
    $("#wDraft")?.addEventListener("click", (e) => busy(e.currentTarget, () => create("draft")));
    $("#wGo")?.addEventListener("click", (e) => busy(e.currentTarget, () => create("running")));
  };
  const create = async (status) => {
    keepInfo();
    const body = { ...st.c, status, start_date: st.c.start_date || null, end_date: st.c.end_date || null, member_ids: st.alloc?.agents || [] };
    if (st.table && !st.skipData) body.import = { rows: tsBuildRows(st.table, st.cfg), source: st.source || null, fields: tsFieldsOf(st.table, st.cfg), ...tsAllocBody(st) };
    if (body.import) body.fields = body.import.fields;
    const r = await api("POST", "/telesale/campaigns", body);
    toast(`Đã tạo chiến dịch ${r.code}${r.import ? ` với ${tsNum(r.import.added)} khách hàng` : ""}${status === "running" ? " — đã kích hoạt" : " (bản nháp)"}`);
    tsBadge();
    location.hash = `#/campaigns?id=${r.id}`;
  };

  const draw = () => {
    drawSteps();
    const b = $("#wBody");
    st.redrawUp = st.redrawAl = null;
    const c = st.c;
    if (st.step === 0) {
      b.innerHTML = `<form id="wForm" class="form" onsubmit="return false">
        <div class="full ts-wh"><h2>Thông tin chiến dịch</h2><p class="muted">Mã chiến dịch được tạo tự động khi lưu.</p></div>
        <label class="full">Tên chiến dịch <b style="color:var(--bad)">*</b><input name="name" maxlength="200" value="${esc(c.name)}" placeholder="VD: Bán chéo thẻ tín dụng – KH tiết kiệm đáo hạn Q1/2027" autofocus></label>
        <label class="full">Mục tiêu / mô tả<textarea name="description" rows="2" maxlength="1000" placeholder="Sản phẩm, ưu đãi, đối tượng khách hàng, chỉ tiêu...">${esc(c.description)}</textarea></label>
        <label>Ngày bắt đầu<input name="start_date" type="date" value="${esc(c.start_date)}"></label>
        <label>Ngày kết thúc <span class="muted">(để trống = liên tục)</span><input name="end_date" type="date" value="${esc(c.end_date)}"></label>
        <label>Giờ được gọi — từ<input name="call_from" type="time" value="${esc(c.call_from)}"></label>
        <label>đến<input name="call_to" type="time" value="${esc(c.call_to)}"></label>
        <label class="ts-chk"><input type="checkbox" name="skip_sunday" ${c.skip_sunday ? "checked" : ""}> Không gọi vào Chủ nhật</label></form>`;
      $("input[name=name]", b).oninput = (e) => { c.name = e.target.value; drawFoot(); };
      $("input[name=name]", b).focus();
    } else if (st.step === 1) {
      b.innerHTML = `<div class="ts-wh"><h2>Danh sách khách hàng</h2><p class="muted">Nhập tệp Excel / CSV danh sách khách hàng cần gọi. Hệ thống tự nhận cột, kiểm tra số điện thoại, loại trùng và số trong danh sách không gọi, nối với hồ sơ CRM sẵn có.</p></div>
        <div id="wUp"></div><form id="wForm" onsubmit="return false" class="form" style="margin-top:12px"><label>Nguồn data <span class="muted">(ghi cho các dòng không có cột Nguồn)</span><input name="source" value="${esc(st.source)}" placeholder="VD: Data KH tiết kiệm đáo hạn T01/2027"></label></form>`;
      st.redrawUp = tsUploader($("#wUp"), st, () => { runCheck(); drawFoot(); });
      $("input[name=source]", b).onchange = (e) => { st.source = e.target.value; runCheck(); };
      if (st.table && !st.check) runCheck();
    } else if (st.step === 2) {
      b.innerHTML = `<div class="ts-wh"><h2>Phân bổ cho nhân viên</h2><p class="muted">${st.skipData ? "Chọn nhân viên tham gia chiến dịch. Danh sách khách hàng sẽ nhập và phân bổ sau trong Kho data." : `Chia <b>${tsNum(st.check?.valid || 0)}</b> khách hàng hợp lệ cho nhân viên thực hiện gọi. Nhân viên được chọn tự động tham gia chiến dịch.`}</p></div><div id="wAl"></div>`;
      if (st.skipData) st.alloc ||= { mode: "pool", agents: [], quotas: {} };
      st.redrawAl = tsAllocator($("#wAl"), st, [], () => { if (!st.skipData) runCheck(); drawFoot(); });
      if (st.skipData) $$(".ts-modes,.ts-allocsum", b).forEach((x) => x.classList.add("hidden"));
      runCheck();
    } else if (st.step === 3) {
      const fields = st.table && !st.skipData ? tsFieldsOf(st.table, st.cfg) : [];
      b.innerHTML = `<form id="wForm" class="form" onsubmit="return false">
        <div class="full ts-wh"><h2>Quy tắc gọi &amp; kịch bản</h2><p class="muted">Hệ thống tự lên lịch gọi lại và thu hồi data theo quy tắc này.</p></div>
        <label>Số lần gọi tối đa khi không nghe máy / máy bận<input name="max_attempts" type="number" min="1" max="20" value="${c.max_attempts}"></label>
        <label>Gọi lại tự động sau (phút)<input name="retry_minutes" type="number" min="5" max="10080" value="${c.retry_minutes}"></label>
        <label>Thu hồi data đã giao mà chưa gọi sau (ngày, 0 = không)<input name="reclaim_days" type="number" min="0" max="365" value="${c.reclaim_days}"></label>
        <label>Data mới tối đa mỗi nhân viên/ngày (0 = không giới hạn)<input name="daily_cap" type="number" min="0" max="5000" value="${c.daily_cap}"></label>
        <label class="full">Kịch bản gọi <span class="muted">— mỗi bước cách nhau một dòng trống; nhân viên thấy từng bước khi gọi</span>
          <textarea name="script" rows="9" placeholder="Chào anh/chị [tên], em là ... từ ...&#10;&#10;Xác minh thông tin khách hàng...&#10;&#10;Giới thiệu sản phẩm / ưu đãi...&#10;&#10;Xử lý từ chối: nếu khách nói 'để suy nghĩ'...&#10;&#10;Chốt & hẹn bước tiếp theo...">${esc(c.script)}</textarea></label>
        ${fields.length ? `<div class="full"><div class="ts-lbl">Thông tin khách hiển thị cho nhân viên khi gọi</div><div class="ts-fchips">${["Mã khách hàng", "Họ tên", "Số điện thoại", ...fields].map((f) => `<span>${esc(f)}</span>`).join("")}</div></div>` : ""}</form>`;
    } else {
      const ch = st.check, a = st.alloc || { agents: [] };
      const MODE = { even: "Chia đều", quota: "Theo số lượng từng người", column: "Theo cột «Nhân viên phụ trách» trong tệp", pool: "Kho chung — nhân viên tự nhận", agent: "Giao một người" };
      const row = (k, val) => `<dt>${k}</dt><dd>${val}</dd>`;
      b.innerHTML = `<div class="ts-wh"><h2>Xem lại &amp; kích hoạt</h2><p class="muted">Kiểm tra lần cuối trước khi tạo. Chiến dịch <b>kích hoạt</b> thì nhân viên thấy ngay trong màn Gọi tiếp; <b>bản nháp</b> thì chưa ai gọi được.</p></div>
        <div class="ts-review">
          <div class="ts-rv"><h3>${icon("target", "sm")}Chiến dịch <a href="javascript:void 0" data-to="0">Sửa</a></h3><dl class="kv">${row("Tên", `<b>${esc(c.name)}</b>`)}${c.description ? row("Mục tiêu", esc(c.description)) : ""}${row("Thời gian", `${c.start_date ? fmtDate(c.start_date) : "…"} – ${c.end_date ? fmtDate(c.end_date) : "liên tục"}`)}${row("Giờ gọi", `${esc(c.call_from)} – ${esc(c.call_to)}${c.skip_sunday ? " · trừ Chủ nhật" : ""}`)}</dl></div>
          <div class="ts-rv"><h3>${icon("users", "sm")}Danh sách khách hàng <a href="javascript:void 0" data-to="1">Sửa</a></h3>${st.skipData || !ch ? '<p class="muted">Chưa nhập — nhập sau trong Kho data &amp; phân bổ.</p>' : `<dl class="kv">${row("Tệp", esc(st.fname))}${row("Sẽ nhập", `<b style="color:var(--ok)">${tsNum(ch.valid)}</b> khách hàng`)}${row("Bỏ qua", `${tsNum(ch.total - ch.valid)} dòng (số sai ${ch.invalid}, trùng ${ch.duplicate_in_file}, không gọi ${ch.dnc})`)}${row("Đã có hồ sơ CRM", tsNum(ch.linked))}${row("Trường thông tin thêm", esc(tsFieldsOf(st.table, st.cfg).join(", ") || "—"))}</dl>`}</div>
          <div class="ts-rv"><h3>${icon("route", "sm")}Phân bổ <a href="javascript:void 0" data-to="2">Sửa</a></h3><dl class="kv">${row("Nhân viên tham gia", a.agents.length ? `${a.agents.length} người` : '<b style="color:var(--warn)">Chưa chọn</b>')}${!st.skipData && ch ? row("Cách phân bổ", MODE[a.mode] || a.mode) + row("Kết quả", `${ch.allocation.map((x) => `${esc(x.agent_name || "")} <b>${tsNum(x.count)}</b>`).join(" · ") || "—"}${ch.pool ? ` · kho chung <b>${tsNum(ch.pool)}</b>` : ""}`) : ""}</dl></div>
          <div class="ts-rv"><h3>${icon("settings", "sm")}Quy tắc <a href="javascript:void 0" data-to="3">Sửa</a></h3><dl class="kv">${row("Không nghe máy", `gọi lại sau ${c.retry_minutes} phút, tối đa ${c.max_attempts} lần`)}${row("Thu hồi data", c.reclaim_days ? `sau ${c.reclaim_days} ngày chưa gọi` : "không")}${row("Giới hạn nhận", c.daily_cap ? `${c.daily_cap} data mới/người/ngày` : "không giới hạn")}${row("Kịch bản", c.script ? `${c.script.split(/\n\s*\n/).filter((x) => x.trim()).length} bước` : '<span class="muted">chưa có</span>')}</dl></div>
        </div>
        ${!a.agents.length ? `<div class="ts-alert bad">${icon("info", "sm")}Chưa có nhân viên tham gia — chiến dịch kích hoạt nhưng chưa ai gọi được.</div>` : ""}`;
      $$("[data-to]", b).forEach((x) => (x.onclick = () => { st.step = +x.dataset.to; draw(); }));
    }
    drawFoot();
  };
  draw();
}

/* nhập thêm danh sách vào chiến dịch có sẵn (Kho data) */
function importModal(c, done) {
  const st = { table: null, cfg: null, check: null, fname: "", source: "", alloc: { mode: c.member_ids.length ? "even" : "pool", agents: c.member_ids.slice(), quotas: {} }, step: 0 };
  const m = openModal(`<div class="m-head"><h2>Nhập danh sách khách hàng — ${esc(c.code || "")} ${esc(c.name)}</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="m-body"><div class="seg ts-msteps"><button class="on" data-s="0">1. Tệp &amp; kiểm tra</button><button data-s="1">2. Phân bổ</button></div><div id="iBody"></div></div>
    <div class="m-foot"><span class="muted grow" id="iSum"></span><button type="button" class="btn" data-close>Hủy</button><button class="btn" id="iPrev" style="display:none">Quay lại</button><button class="btn primary" id="iGo" disabled>Tiếp tục</button></div>`, true);
  m.classList.add("xwide");
  let t = 0;
  const check = () => {
    clearTimeout(t);
    if (!st.table || !st.cfg?.map?.includes("phone")) { st.check = null; foot(); return; }
    t = setTimeout(async () => {
      try { st.check = await api("POST", "/telesale/validate", { campaign_id: c.id, rows: tsBuildRows(st.table, st.cfg), source: st.source || null, ...tsAllocBody(st) }); } catch (e) { fail(e); return; }
      st.redraw?.(); foot();
    }, 350);
  };
  const foot = () => {
    $("#iSum", m).textContent = st.check ? `${tsNum(st.check.valid)} / ${tsNum(st.check.total)} dòng hợp lệ` : "";
    $("#iGo", m).disabled = !(st.check && st.check.valid > 0);
    $("#iGo", m).textContent = st.step ? `Nhập ${tsNum(st.check?.valid || 0)} khách hàng` : "Tiếp tục";
    $("#iPrev", m).style.display = st.step ? "" : "none";
    $$(".ts-msteps button", m).forEach((b) => b.classList.toggle("on", +b.dataset.s === st.step));
  };
  const draw = () => {
    const b = $("#iBody", m);
    if (st.step === 0) {
      b.innerHTML = '<div id="iUp"></div><div class="form" style="margin-top:10px"><label>Nguồn data (cho dòng không có cột Nguồn)<input id="iSrc" placeholder="VD: Data tháng 01/2027"></label></div>';
      $("#iSrc", b).value = st.source; $("#iSrc", b).onchange = (e) => { st.source = e.target.value; check(); };
      st.redraw = tsUploader($("#iUp", b), st, check, { campaign: true });
    } else st.redraw = tsAllocator(b, st, c.member_ids, check);
    foot();
  };
  $("#iPrev", m).onclick = () => { st.step = 0; draw(); };
  $$(".ts-msteps button", m).forEach((x) => (x.onclick = () => { if (+x.dataset.s === 1 && !(st.check && st.check.valid)) return; st.step = +x.dataset.s; draw(); }));
  $("#iGo", m).onclick = (e) => {
    if (!st.step) { st.step = 1; draw(); check(); return; }
    busy(e.currentTarget, async () => {
      const r = await api("POST", `/telesale/campaigns/${c.id}/import`, { rows: tsBuildRows(st.table, st.cfg), source: st.source || null, fields: tsFieldsOf(st.table, st.cfg), ...tsAllocBody(st) });
      closeModal();
      toast(`Đã nhập ${tsNum(r.added)} khách hàng${r.allocation.length ? ` · giao cho ${r.allocation.length} nhân viên` : ""}${r.pool ? ` · ${tsNum(r.pool)} vào kho chung` : ""}${r.total - r.added ? ` · bỏ qua ${tsNum(r.total - r.added)} dòng` : ""}`);
      done();
    });
  };
  draw();
}

async function viewTsData(params) {
  const v = $("#view");
  if (!isManager()) { v.innerHTML = '<div class="card"><div class="empty">Chỉ quản lý hoặc trưởng nhóm được quản lý kho data.</div></div>'; return; }
  const r = await api("GET", "/telesale/campaigns").catch(fail);
  if (!r) return;
  const camps = r.items;
  const st = { camp: +(params.get("c") || tsSt().dcamp || 0), state: params.get("state") || "", agent: "", q: "", page: 1, sel: new Set(), tab: params.get("tab") === "dnc" ? "dnc" : "data" };
  if (!camps.some((c) => c.id === st.camp)) st.camp = camps[0]?.id || 0;
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Kho data &amp; phân bổ</h1><p>Nhập data, chống trùng, chia cho nhân viên, thu hồi, danh sách không gọi</p></div>
    <div class="row" style="gap:8px;flex-wrap:wrap"><div class="seg"><button data-tab="data" class="${st.tab === "data" ? "on" : ""}">Data chiến dịch</button><button data-tab="dnc" class="${st.tab === "dnc" ? "on" : ""}">Danh sách không gọi</button></div></div></div>
    <div id="dBody"></div>`;
  $$("[data-tab]", v).forEach((b) => (b.onclick = () => { st.tab = b.dataset.tab; $$("[data-tab]", v).forEach((x) => x.classList.toggle("on", x === b)); draw(); }));
  const draw = () => (st.tab === "dnc" ? dncView($("#dBody")) : dataView());

  const dataView = async () => {
    const body = $("#dBody");
    if (!camps.length) { body.innerHTML = `<div class="card"><div class="empty">Chưa có chiến dịch. <a href="#/campaigns">Tạo chiến dịch</a> trước rồi nhập data.</div></div>`; return; }
    tsSave({ dcamp: st.camp });
    const c = await api("GET", `/telesale/campaigns/${st.camp}`).catch(fail);
    if (!c) return;
    const s = c.stats;
    const chips = [["", "Tất cả", s.total], ["unassigned", "Chưa giao", s.fresh], ["assigned", "Đã giao, chưa gọi", s.assigned], ["retry", "Gọi lại tự động", s.retry], ["callback", "Hẹn gọi lại", s.callback], ["done", "Đã xong", s.done], ["dnc", "Không gọi", s.dnc]];
    body.innerHTML = `<div class="card ts-dhead"><div class="ts-drow">
        <label class="ts-csel">Chiến dịch<select id="dCamp">${camps.map((x) => `<option value="${x.id}" ${x.id === st.camp ? "selected" : ""}>${esc(x.code ? x.code + " · " : "")}${esc(x.name)} · ${TS_STATUS[x.status]}</option>`).join("")}</select></label>
        <div class="ts-dacts"><button class="btn primary" id="dImp">${icon("upload", "sm")}Nhập Excel / CSV</button><button class="btn" id="dCrm">${icon("users", "sm")}Lấy từ CRM</button>
        <button class="btn" id="dDist">${icon("route", "sm")}Chia đều</button><button class="btn" id="dRec">${icon("refresh", "sm")}Thu hồi</button></div></div>
        <div class="ts-chips">${chips.map(([k, l, n]) => `<button class="qchip ${st.state === k ? "on" : ""}" data-state="${k}" ${n ? "" : "data-zero"}>${l}<span>${tsNum(n)}</span></button>`).join("")}</div>
        ${c.agents.length ? `<div class="ts-agents">${c.agents.filter((a) => a.member || a.held || a.pending).map((a) => `<button class="ts-ag ${String(st.agent) === String(a.agent_id) ? "on" : ""}" data-agent="${a.agent_id}" title="Đang giữ ${a.held} chưa gọi · ${a.pending} đang theo dõi · ${a.done} xong">${avatar(a.agent_name || "?", null, "sm")}<span class="ell">${esc(a.agent_name || "—")}</span><b>${tsNum(a.held)}</b><small>${tsNum(a.pending)}</small></button>`).join("")}${st.agent !== "" ? '<button class="ts-ag" data-agent="">Mọi người ✕</button>' : ""}</div>` : ""}
      </div>
      <div class="card table-card"><div class="card-h ts-th"><div class="mon-search" style="width:280px">${icon("search", "sm")}<input id="dQ" placeholder="Tìm tên, số điện thoại, nguồn…" value="${esc(st.q)}"></div>
        <div class="ts-bulk hidden" id="dBulk"><b id="dSelN"></b><select id="dAssign"><option value="">Giao cho…</option>${tsUsers().map((u) => `<option value="${u.id}">${esc(u.name)}</option>`).join("")}</select>
          <button class="btn sm" data-bulk="unassign">Thu hồi</button><button class="btn sm" data-bulk="reset">Gọi lại từ đầu</button><button class="btn sm danger" data-bulk="delete">Xóa</button></div></div>
        <div id="dTable"><div class="empty">Đang tải...</div></div></div>`;
    $("#dCamp").onchange = (e) => { st.camp = +e.target.value; st.page = 1; st.sel.clear(); st.agent = ""; dataView(); };
    $$("[data-state]", body).forEach((b) => (b.onclick = () => { st.state = b.dataset.state; st.page = 1; st.sel.clear(); dataView(); }));
    $$("[data-agent]", body).forEach((b) => (b.onclick = () => { st.agent = st.agent === b.dataset.agent ? "" : b.dataset.agent; st.page = 1; st.sel.clear(); dataView(); }));
    $("#dImp").onclick = () => importModal(c, dataView);
    $("#dCrm").onclick = () => crmModal(c, dataView);
    $("#dDist").onclick = () => distModal(c, dataView);
    $("#dRec").onclick = () => reclaimModal(c, dataView);
    const qi = $("#dQ");
    qi.oninput = () => { clearTimeout(qi.t); qi.t = setTimeout(() => { st.q = qi.value; st.page = 1; loadTable(); }, 300); };
    $("#dAssign").onchange = (e) => e.target.value && bulk("assign", +e.target.value);
    $$("[data-bulk]", body).forEach((b) => (b.onclick = () => bulk(b.dataset.bulk)));
    loadTable();
  };
  const bulk = async (action, agent) => {
    const ids = [...st.sel];
    if (!ids.length) return;
    if (action === "delete" && !confirm(`Xóa ${ids.length} số khỏi chiến dịch (kèm kết quả gọi)?`)) return;
    if (action === "reset" && !confirm(`Đặt lại ${ids.length} số về "Chưa gọi" để gọi lại từ đầu?`)) return;
    try { const r = await api("POST", "/telesale/contacts/bulk", { ids, action, agent_id: agent }); toast(`Đã cập nhật ${r.affected} số`); st.sel.clear(); dataView(); } catch (e) { fail(e); }
  };
  const loadTable = async () => {
    const qs = new URLSearchParams({ page: st.page, size: 50 });
    if (st.state) qs.set("state", st.state);
    if (st.agent !== "") qs.set("agent_id", st.agent);
    if (st.q) qs.set("q", st.q);
    const r = await api("GET", `/telesale/campaigns/${st.camp}/contacts?${qs}`).catch(fail);
    const t = $("#dTable");
    if (!r || !t) return;
    const pages = Math.max(1, Math.ceil(r.total / r.size));
    t.innerHTML = r.items.length ? `<div class="table-wrap"><table class="tbl"><thead><tr><th style="width:34px"><input type="checkbox" id="dAll"></th><th>Khách</th><th>Điện thoại</th><th>Nguồn / thông tin</th><th>Trạng thái</th><th>Kết quả gần nhất</th><th>Nhân viên</th><th>Lần gọi</th><th>Cập nhật</th></tr></thead><tbody>
      ${r.items.map((x) => `<tr><td><input type="checkbox" class="dChk" value="${x.id}" ${st.sel.has(x.id) ? "checked" : ""}></td>
        <td><b>${esc(x.name)}</b>${x.external_id ? `<div class="muted ts-sub">${esc(x.external_id)}</div>` : ""}${x.lead_id || x.customer_id ? ` <a href="javascript:void 0" class="ts-crm" data-crm="${x.customer_id ? "customer" : "lead"}:${x.customer_id || x.lead_id}" title="Mở hồ sơ CRM">${x.customer_id ? "KH" : "KTN"}</a>` : ""}</td>
        <td>${telLink(x.phone)}${x.phone2 ? `<div class="ts-sub">${telLink(x.phone2)}</div>` : ""}</td><td class="t2"><div class="ell" style="max-width:240px">${esc([x.source, x.info].filter(Boolean).join(" · ") || "—")}</div></td>
        <td>${pill(TS_STATE_PILL[x.state] || "low", x.state_label)}${x.state === "callback" && x.next_call_at ? `<div class="muted ts-sub">${tsWhen(x.next_call_at)}</div>` : x.state === "retry" && x.next_call_at ? `<div class="muted ts-sub">gọi lại ${tsWhen(x.next_call_at)}</div>` : ""}</td>
        <td>${x.last_result ? pill(TS_RES_PILL[x.last_result] || "low", x.last_result_label) : '<span class="muted">—</span>'}${x.note ? `<div class="muted ts-sub ell" style="max-width:220px" title="${esc(x.note)}">${esc(x.note)}</div>` : ""}</td>
        <td>${x.agent_name ? esc(x.agent_name) : '<span class="muted">Kho chung</span>'}</td><td>${x.attempts}</td><td class="t2">${ago(x.updated_at)}</td></tr>`).join("")}</tbody></table></div>
      <div class="ts-pager"><span class="muted">${tsNum(r.total)} số · trang ${r.page}/${pages}</span><button class="btn sm" id="pPrev" ${r.page <= 1 ? "disabled" : ""}>‹ Trước</button><button class="btn sm" id="pNext" ${r.page >= pages ? "disabled" : ""}>Sau ›</button></div>`
      : `<div class="empty">${st.state || st.agent !== "" || st.q ? "Không có số nào khớp bộ lọc." : 'Chiến dịch chưa có data — bấm <b>Nhập Excel / CSV</b> hoặc <b>Lấy từ CRM</b>.'}</div>`;
    const syncBulk = () => { const n = st.sel.size; $("#dBulk")?.classList.toggle("hidden", !n); if ($("#dSelN")) $("#dSelN").textContent = `Đã chọn ${n}`; };
    $$(".dChk", t).forEach((c) => (c.onchange = () => { c.checked ? st.sel.add(+c.value) : st.sel.delete(+c.value); syncBulk(); }));
    $("#dAll", t)?.addEventListener("change", (e) => { $$(".dChk", t).forEach((c) => { c.checked = e.target.checked; e.target.checked ? st.sel.add(+c.value) : st.sel.delete(+c.value); }); syncBulk(); });
    $$("[data-crm]", t).forEach((a) => (a.onclick = () => { const [ty, id] = a.dataset.crm.split(":"); openDetail(ty, +id); }));
    $("#pPrev", t)?.addEventListener("click", () => { st.page--; loadTable(); });
    $("#pNext", t)?.addEventListener("click", () => { st.page++; loadTable(); });
    syncBulk();
  };
  draw();
}

function crmModal(c, done) {
  const owners = tsUsers();
  formModal(`Lấy data từ CRM vào «${c.name}»`, [
    { k: "kind", label: "Lấy từ", type: "select", options: { leads: "Khách tiềm năng", customers: "Khách hàng" }, full: true },
    { k: "status", label: "Trạng thái khách tiềm năng", type: "select", options: { "": "— Mọi trạng thái —", ...LABELS.status } },
    { k: "source", label: "Nguồn chứa", ph: "VD: Facebook" },
    { k: "owner_id", label: "Người phụ trách", type: "select", options: { "": "— Mọi người —", ...Object.fromEntries(owners.map((u) => [u.id, u.name])) } },
    { k: "limit", label: "Tối đa bao nhiêu bản ghi", type: "number", ph: "1000" },
  ], { kind: "leads", limit: 1000 }, async (d) => {
    const r = await api("POST", `/telesale/campaigns/${c.id}/import-crm`, { ...d, owner_id: d.owner_id ? +d.owner_id : null, limit: d.limit || 1000 });
    toast(`Đã thêm ${r.added} số${r.duplicate ? ` · ${r.duplicate} đã có trong chiến dịch` : ""}${r.dnc ? ` · ${r.dnc} trong danh sách không gọi` : ""}`);
    done();
  });
}

function distModal(c, done) {
  const users = tsUsers();
  const m = openModal(`<form id="dform"><div class="m-head"><h2>Chia đều data chưa giao</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="m-body"><p class="muted" style="margin-top:0">Kho chung đang có <b>${tsNum(c.stats.fresh)}</b> số chưa giao. Data được chia lần lượt cho từng người (chia vòng). Nhân viên cũng có thể tự nhận số từ kho chung khi bấm <b>Gọi tiếp</b>.</p>
      <div class="ts-lbl">Chia cho</div><div class="ts-members">${users.map((u) => `<label><input type="checkbox" name="ag" value="${u.id}" ${c.member_ids.includes(u.id) ? "checked" : ""}>${avatar(u.name, null, "sm")}<span class="ell">${esc(u.name)}</span>${c.member_ids.includes(u.id) ? '<small class="muted">trong chiến dịch</small>' : ""}</label>`).join("")}</div>
      <div class="form" style="margin-top:12px"><label>Mỗi người tối đa (để trống = chia hết)<input name="per" type="number" min="1" placeholder="VD: 150"></label></div></div>
    <div class="m-foot"><button type="button" class="btn" data-close>Hủy</button><button class="btn primary" ${c.stats.fresh ? "" : "disabled"}>Chia data</button></div></form>`);
  $("#dform", m).onsubmit = (e) => {
    e.preventDefault();
    const ids = $$("input[name=ag]:checked", m).map((i) => +i.value);
    if (!ids.length) return toast("Chọn ít nhất một nhân viên", true);
    busy(e.submitter, async () => {
      const r = await api("POST", `/telesale/campaigns/${c.id}/distribute`, { agent_ids: ids, per_agent: +e.target.elements.per.value || null });
      closeModal(); toast(`Đã chia ${r.total} số: ${r.agents.map((a) => `${a.agent_name} ${a.count}`).join(", ") || "—"}`); done();
    });
  };
}

function reclaimModal(c, done) {
  formModal("Thu hồi data về kho chung", [
    { k: "agent_id", label: "Của nhân viên", type: "select", options: { "": "— Tất cả nhân viên —", ...Object.fromEntries(c.agents.map((a) => [a.agent_id, `${a.agent_name} (đang giữ ${a.held})`])) }, full: true },
    { k: "scope", label: "Loại data", type: "select", options: { new: "Chỉ số chưa gọi", pending: "Cả số đang gọi lại / hẹn gọi lại" }, full: true },
    { k: "idle_days", label: "Chỉ số đã giao quá (ngày) — để trống = mọi số", type: "number", full: true },
  ], { scope: "new" }, async (d) => {
    const r = await api("POST", `/telesale/campaigns/${c.id}/reclaim`, { agent_id: d.agent_id ? +d.agent_id : null, scope: d.scope, idle_days: d.idle_days || null });
    toast(`Đã thu hồi ${r.reclaimed} số về kho chung`); done();
  });
}

async function dncView(body) {
  const st = { q: "", page: 1 };
  body.innerHTML = `<div class="card table-card"><div class="card-h ts-th"><div class="mon-search" style="width:280px">${icon("search", "sm")}<input id="nQ" placeholder="Tìm số điện thoại…"></div>
    <button class="btn primary" id="nAdd">${icon("plus", "sm")}Thêm số</button></div><div id="nTable"></div></div>
    <p class="muted mon-note">Số trong danh sách này không bao giờ được đưa vào chiến dịch nữa; số đang chờ gọi sẽ chuyển sang "Không gọi". Khi nhân viên chọn kết quả <b>Không gọi lại nữa</b>, số được thêm tự động.</p>`;
  const load = async () => {
    const r = await api("GET", `/telesale/dnc?page=${st.page}&q=${encodeURIComponent(st.q)}`).catch(fail);
    if (!r || !$("#nTable")) return;
    $("#nTable").innerHTML = r.items.length ? `<div class="table-wrap"><table class="tbl"><thead><tr><th>Số điện thoại</th><th>Lý do</th><th>Người thêm</th><th>Thời gian</th><th></th></tr></thead><tbody>
      ${r.items.map((x) => `<tr><td><b>${esc(x.phone)}</b></td><td class="t2">${esc(x.reason || "—")}</td><td>${esc(x.created_by_name || "—")}</td><td class="t2">${fmtTime(x.created_at)}</td><td><button class="btn sm" data-del="${x.id}">Gỡ khỏi danh sách</button></td></tr>`).join("")}</tbody></table></div>
      <div class="ts-pager"><span class="muted">${tsNum(r.total)} số</span></div>` : '<div class="empty">Danh sách trống.</div>';
    $$("[data-del]", body).forEach((b) => (b.onclick = () => { if (confirm("Gỡ số này khỏi danh sách không gọi?")) busy(b, async () => { await api("DELETE", `/telesale/dnc/${b.dataset.del}`); load(); }); }));
  };
  $("#nQ").oninput = (e) => { clearTimeout(st.t); st.t = setTimeout(() => { st.q = e.target.value; load(); }, 300); };
  $("#nAdd").onclick = () => formModal("Thêm vào danh sách không gọi", [
    { k: "phones", label: "Số điện thoại (mỗi dòng một số, hoặc cách nhau bởi dấu phẩy)", type: "textarea", full: true, required: true },
    { k: "reason", label: "Lý do", full: true, ph: "VD: Khách yêu cầu không gọi" },
  ], {}, async (d) => { const r = await api("POST", "/telesale/dnc", d); toast(`Đã thêm ${r.added} số${r.invalid ? ` · ${r.invalid} số sai` : ""}${r.blocked ? ` · ${r.blocked} số đang chờ gọi đã chuyển sang Không gọi` : ""}`); load(); });
  load();
}

/* ================================================================== LỊCH GỌI LẠI */
async function viewCallbacks(params) {
  const v = $("#view");
  const st = { when: params.get("when") || "today", scope: tsSt().cbscope || "mine", agent: "" };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Lịch gọi lại</h1><p>Các cuộc hẹn gọi lại và số đang chờ gọi lại tự động</p></div>
    <div class="row" style="gap:8px">${isManager() ? `<div class="seg" id="cbScope"><button data-scope="mine" class="${st.scope === "mine" ? "on" : ""}">Của tôi</button><button data-scope="all" class="${st.scope === "all" ? "on" : ""}">Cả đội</button></div><select id="cbAgent" class="${st.scope === "all" ? "" : "hidden"}"><option value="">Mọi nhân viên</option>${tsUsers().map((u) => `<option value="${u.id}">${esc(u.name)}</option>`).join("")}</select>` : ""}</div></div>
    <div id="cbBody"><div class="card"><div class="empty">Đang tải...</div></div></div>`;
  const load = async () => {
    const qs = new URLSearchParams({ when: st.when, scope: st.scope });
    if (st.agent) qs.set("agent_id", st.agent);
    const r = await api("GET", `/telesale/callbacks?${qs}`).catch(fail);
    if (!r || !$("#cbBody")) return;
    const tabs = [["overdue", "Quá giờ", r.counts.overdue, "bad"], ["today", "Hôm nay", r.counts.today, ""], ["upcoming", "Sắp tới", r.counts.upcoming, ""], ["retry", "Gọi lại tự động", r.counts.retry, ""]];
    $("#cbBody").innerHTML = `<div class="card table-card"><div class="card-h ts-th"><div class="seg">${tabs.map(([k, l, n, c]) => `<button class="${st.when === k ? "on" : ""}" data-when="${k}">${l} <span class="n ${c && n ? "bad" : ""}">${n}</span></button>`).join("")}</div></div>
      ${r.items.length ? `<div class="table-wrap"><table class="tbl"><thead><tr><th>Thời gian</th><th>Khách</th><th>Chiến dịch</th><th>Kết quả lần trước</th><th>Ghi chú</th>${st.scope === "all" ? "<th>Nhân viên</th>" : ""}<th>Lần gọi</th><th></th></tr></thead><tbody>
        ${r.items.map((x) => `<tr><td style="white-space:nowrap"><b style="${x.overdue && x.state === "callback" ? "color:var(--bad)" : ""}">${tsWhen(x.next_call_at)}</b>${x.overdue && x.state === "callback" ? `<div class="ts-sub" style="color:var(--bad)">trễ ${ago(x.next_call_at).replace(" trước", "")}</div>` : ""}</td>
          <td><b>${esc(x.name)}</b><div class="muted ts-sub">${esc(x.phone)}</div></td><td class="t2">${esc(x.campaign_name || "")}</td>
          <td>${x.last_result ? pill(TS_RES_PILL[x.last_result] || "low", x.last_result_label) : "—"}</td>
          <td class="t2"><div class="ell" style="max-width:260px" title="${esc(x.note || "")}">${esc(x.note || "—")}</div></td>
          ${st.scope === "all" ? `<td>${esc(x.agent_name || "—")}</td>` : ""}<td>${x.attempts}</td>
          <td style="white-space:nowrap"><button class="btn sm primary" data-call="${x.id}" data-camp="${x.campaign_id}">${icon("phone", "sm")}Gọi ngay</button> <button class="btn sm" data-move="${x.id}" data-at="${esc(x.next_call_at || "")}">Đổi giờ</button></td></tr>`).join("")}</tbody></table></div>`
        : `<div class="empty">${st.when === "overdue" ? "Không có cuộc hẹn nào quá giờ 👍" : st.when === "today" ? "Hôm nay không có lịch hẹn." : st.when === "upcoming" ? "Chưa có lịch hẹn sắp tới." : "Không có số nào chờ gọi lại tự động."}</div>`}</div>`;
    $$("[data-when]", v).forEach((b) => (b.onclick = () => { st.when = b.dataset.when; load(); }));
    $$("[data-call]", v).forEach((b) => (b.onclick = () => { location.hash = `#/dial?c=${b.dataset.camp}&open=${b.dataset.call}`; }));
    $$("[data-move]", v).forEach((b) => (b.onclick = () => formModal("Đổi giờ gọi lại", [{ k: "next_call_at", label: "Gọi lại lúc", type: "datetime-local", full: true, required: true }], { next_call_at: vnFromIso(b.dataset.at) },
      async (d) => { await api("PATCH", `/telesale/contacts/${b.dataset.move}`, d); toast("Đã đổi giờ"); load(); tsBadge(); })));
  };
  $$("[data-scope]", v).forEach((b) => (b.onclick = () => { st.scope = b.dataset.scope; tsSave({ cbscope: st.scope }); $$("[data-scope]", v).forEach((x) => x.classList.toggle("on", x === b)); $("#cbAgent")?.classList.toggle("hidden", st.scope !== "all"); load(); }));
  $("#cbAgent")?.addEventListener("change", (e) => { st.agent = e.target.value; load(); });
  await load();
  S.timers.push(setInterval(load, 60000));
}
