import {
  suggest,
  places,
  ordered,
  days,
  clashes,
  normalize,
  budget,
  rates,
  convert,
  categories,
  csv,
} from "./domain.mjs";
const $ = (s) => document.querySelector(s),
  app = $("#app"),
  modal = $("dialog");
const esc = (x) =>
  String(x ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
const icon = (n) => (n ? `<i data-lucide="${n}"></i>` : "");
const btn = (cmd, title = "", symbol = "", cls = "light", tip = title) =>
  `<button type="button" class="${cls}" data-cmd="${esc(cmd)}" title="${esc(tip)}" aria-label="${esc(tip)}">${icon(symbol)}${esc(title)}</button>`;
const primary = (cmd, title, symbol = "plus") =>
  btn(cmd, title, symbol, "primary");
const logo = `<div class="logo"><b>${icon("send")}</b>TravelMate</div>`;
const field = (name, label, value = "", type = "text", attrs = "required") =>
  `<label>${label}<input name="${name}" type="${type}" value="${esc(value)}" ${attrs}></label>`;
const select = (name, label, opts, value, number = false) =>
  `<label>${label}<select name="${name}">${opts.map((v, i) => `<option value="${esc(number ? i : v)}" ${(number ? i : v) == value ? "selected" : ""}>${esc(v)}</option>`).join("")}</select></label>`;
const row = (...s) => `<div class="row">${s.join("")}</div>`;
const empty = (message, symbol = "map") =>
  `<div class="empty">${icon(symbol)}${esc(message)}</div>`;
const photos = ["bay.jpg", "city.jpg", "lake.jpg"];
const photo = (p) => photos[p.cover] || photos[0];
const today = (offset = 0) =>
  new Date(Date.now() + 7 * 36e5 + offset * 864e5).toISOString().slice(0, 10);
const date = (d) => d.split("-").reverse().join("/");
const money = (n) => n.toLocaleString("vi-VN") + " ₫";
const uid = () => crypto.randomUUID();
const cache = () => JSON.parse(localStorage.getItem("travel-cache") || "{}");
let auth = JSON.parse(localStorage.getItem("travel-auth")),
  profile,
  trip,
  page = 1,
  status = "",
  tab = 0,
  day,
  alerts = [],
  offline = !navigator.onLine,
  items = [],
  ideas = [],
  files = [],
  filter = "",
  timer,
  refreshing;
const remember = (a) => {
  auth = a;
  localStorage.setItem("travel-auth", JSON.stringify(a));
};
function toast(msg) {
  const el = $("#toast");
  el.textContent = msg;
  el.className = "show";
  clearTimeout(timer);
  timer = setTimeout(() => (el.className = ""), 4000);
}
function paint() {
  lucide.createIcons();
  for (const el of document.querySelectorAll(
    ".sections .active, aside .active",
  )) {
    const box = el.parentElement;
    box.scrollLeft = el.offsetLeft - box.offsetLeft - 20;
    box.scrollTop = el.offsetTop - box.offsetTop - 55;
  }
}
function logout() {
  remember(null);
  localStorage.removeItem("travel-cache");
  localStorage.removeItem("travel-profile");
  profile = trip = null;
  alerts = [];
  modal.close();
  history.replaceState(null, "", "/");
  login();
}
async function api(path, data, method = data ? "POST" : "GET", retry = true) {
  const response = await fetch(path, {
    method,
    headers: {
      Authorization: "Bearer " + auth?.accessToken,
      ...(data instanceof FormData
        ? {}
        : { "Content-Type": "application/json" }),
    },
    body: data instanceof FormData ? data : JSON.stringify(data),
  });
  if (response.status === 401 && path.startsWith("/api/") && retry) {
    refreshing ??= api("/auth/refresh", auth)
      .then(remember)
      .catch(() => {
        logout();
        throw Error("Vui lòng đăng nhập lại");
      })
      .finally(() => (refreshing = null));
    await refreshing;
    return api(path, data, method, false);
  }
  if (!response.ok) {
    if (response.status === 409) {
      modal.close();
      await openTrip(trip.id, false);
      throw Error("Chuyến đi đã thay đổi. Đã tải lại, vui lòng thử lại.");
    }
    throw Error(
      (await response.json().catch(() => null))?.error ||
        {
          401: "Sai email hoặc mật khẩu",
          403: "Bạn không có quyền thực hiện",
          404: "Không tìm thấy chuyến đi",
          400: "Vui lòng kiểm tra dữ liệu hoặc kích thước tệp",
        }[response.status] ||
        "Không thể hoàn tất thao tác",
    );
  }
  if (response.headers.has("content-disposition")) return response.blob();
  return response.json().catch(() => null);
}
async function safe(fn) {
  try {
    await fn();
  } catch (e) {
    if (modal.open && $("dialog .error"))
      $("dialog .error").textContent = e.message;
    else toast(e.message);
  }
}
function dialog(title, html, submit, label = "Lưu") {
  modal.innerHTML = `<div class="between"><h2>${title}</h2>${btn("close", "", "x", "ghost", "Đóng")}</div><form>${html}<div class="error" role="alert"></div>${submit ? `<button class="primary wide">${label}</button>` : ""}</form>`;
  const form = $("dialog form");
  form.onsubmit = (e) => {
    e.preventDefault();
    if (!submit) return;
    safe(async () => {
      const b = form.querySelector(".wide");
      b.disabled = true;
      try {
        await submit(Object.fromEntries(new FormData(form)));
        if ($("dialog form") === form) modal.close();
      } finally {
        b.disabled = false;
      }
    });
  };
  if (!modal.open) modal.showModal();
  paint();
}
function login(reg = false) {
  app.innerHTML = `<main class="auth"><section class="scenic">${logo}<div><span class="pin">${icon("map-pin")} Vịnh Hạ Long, Việt Nam</span><h1>Đi xa hơn.<br><em>Lo ít hơn.</em></h1><p>Lịch trình, chi phí và bạn đồng hành.<br>Gói gọn trong từng chuyến đi.</p></div></section>
<section class="access"><form>${logo}<h2>${reg ? "Tạo tài khoản" : "Chào mừng trở lại"}</h2><p>${reg ? "Lên kế hoạch cho chuyến đi đầu tiên của bạn." : "Đăng nhập để tiếp tục hành trình của bạn."}</p>
${field("email", "Email", "", "email", 'required autocomplete="email" placeholder="ban@example.com"')}
<div class="password">${field("password", "Mật khẩu", "", "password", 'required minlength="8" maxlength="128" placeholder="Ít nhất 8 ký tự" autocomplete="' + (reg ? "new" : "current") + '-password"')}${btn("eye", "", "eye", "ghost", "Hiện hoặc ẩn mật khẩu")}</div>
<button class="primary wide">${reg ? "Đăng ký" : "Đăng nhập"} ${icon("arrow-right")}</button>
<div class="divider">hoặc</div>${btn("demo", "Khám phá bản dùng thử", "compass", "light wide")}
<center>${reg ? "Đã có tài khoản?" : "Chưa có tài khoản?"} ${btn(reg ? "login" : "register", reg ? "Đăng nhập" : "Đăng ký ngay", "", "link")}</center></form></section></main>`;
  $("form").onsubmit = (e) => {
    e.preventDefault();
    const body = Object.fromEntries(new FormData(e.target));
    safe(async () => {
      remember(await api("/auth/" + (reg ? "register" : "login"), body));
      await start();
    });
  };
  paint();
}
async function demo() {
  remember(
    await api("/auth/register", {
      email: "demo-" + uid() + "@example.org",
      password: uid(),
    }),
  );
  await api(
    "/api/me",
    {
      name: "Minh Anh",
      budget: "Vừa phải",
      pace: "Cân bằng",
      food: "Địa phương",
    },
    "PUT",
  );
  for (const [cover, title, destination, offset] of [
    [0, "Hè trên vịnh Hạ Long", "Hạ Long", 7],
    [1, "Cuối tuần ở Đà Nẵng", "Đà Nẵng", 32],
    [2, "Dấu chân Dolomites", "Ý", -20],
  ]) {
    let p = {
      title,
      destination,
      cover,
      start: today(offset),
      end: today(offset + 3),
      total: 6000000,
      limits: [1500000, 1500000, 2000000, 1000000],
      places: cover ? [] : [places[0]],
      packing: [
        { name: "Căn cước công dân", category: 0, isChecked: true },
        { name: "Sạc dự phòng", category: 2, isChecked: false },
      ],
      expenses: [
        { amount: 1800000, currency: "VND", category: 2, note: "Đặt phòng" },
        { amount: 350000, currency: "VND", category: 1, note: "Vé xe" },
      ],
    };
    p.activities = ordered(
      suggest(p, { food: "Địa phương" }).map((x) => ({ ...x, id: uid() })),
    );
    await api("/api/trips", p);
  }
  await start();
}

function chrome(html) {
  app.innerHTML = `<header><div class="wrap between"><div class="flex"><a href="/" aria-label="Trang chủ">${logo}</a>${btn("home", "Chuyến đi", "luggage", "nav")}${btn("discover", "Khám phá", "compass", "ghost")}</div><div class="flex">${btn("alerts", "", "bell", alerts.length ? "dot ghost" : "ghost", "Thông báo")}${btn("profile", profile.name[0].toUpperCase(), "", "avatar", "Hồ sơ")}</div></div></header>
${offline ? '<div class="offline">Ngoại tuyến · Chỉ xem dữ liệu đã lưu</div>' : ""}<main class="wrap">${html}</main>`;
  paint();
}
const statusName = (p) =>
  p.end < today() ? "Đã kết thúc" : p.start > today() ? "Sắp tới" : "Đang đi";
function home(total) {
  const filters = [
    ["", "Tất cả"],
    ["upcoming", "Sắp tới"],
    ["current", "Đang đi"],
    ["completed", "Đã kết thúc"],
  ];
  chrome(`<section class="hero welcome"><div><span class="eyebrow">TRAVELMATE &nbsp; / &nbsp; SỔ TAY DU LỊCH</span><h1>Xin chào, ${esc(profile.name.split(" ").at(-1))}!</h1><p>Hành trình tiếp theo của bạn bắt đầu từ đâu?</p></div>${offline ? "" : primary("new", "Tạo chuyến đi")}</section>
<div class="between heading"><h2>Chuyến đi của tôi <span class="count">${total}</span></h2><div class="tabs">${filters.map(([v, n]) => btn("filter:" + v, n, "", v === status ? "active" : "ghost")).join("")}</div></div>
<div class="cards">${items.map(({ plan: p, id, role }) => `<button class="card" data-cmd="open:${id}"><div class="image" style="background-image:url(/${photo(p)})"><span class="badge">${statusName(p)}</span><span class="duration">${days(p).length} ngày</span></div><div class="info"><small>${icon("map-pin")} ${esc(p.destination)} ${role !== "owner" ? " · Được chia sẻ" : ""}</small><h3>${esc(p.title)}</h3><div class="between"><span>${icon("calendar-days")} ${date(p.start)} – ${date(p.end)}</span>${icon("arrow-up-right")}</div></div></button>`).join("")}${items.length && !offline ? btn("new", "Thêm chuyến đi", "plus", "addcard") : ""}</div>
${items.length ? "" : empty(offline ? "Chưa lưu hành trình nào" : "Chưa có chuyến đi trong mục này", "backpack")}
<center>${page > 1 ? btn("prev", "Trước", "chevron-left") : ""} ${page * 6 < total ? btn("next", "Tiếp", "chevron-right") : ""}</center>`);
}
function saveCache(list) {
  const data = cache();
  for (const t of list) data[t.id] = { ...t, members: null, pending: null };
  try {
    localStorage.setItem("travel-cache", JSON.stringify(data));
    localStorage.setItem("travel-profile", JSON.stringify(profile));
  } catch {
    toast("Không đủ bộ nhớ ngoại tuyến");
  }
}
async function list() {
  trip = null;
  if (offline) {
    const all = Object.values(cache()).filter(
      (t) =>
        !status ||
        statusName(t.plan) ===
          { current: "Đang đi", upcoming: "Sắp tới", completed: "Đã kết thúc" }[
            status
          ],
    );
    items = all.slice((page - 1) * 6, page * 6);
    home(all.length);
    return;
  }
  const result = await api("/api/trips?status=" + status + "&page=" + page);
  items = result.items;
  saveCache(items);
  home(result.total);
}
const tabs = [
  ["Lịch trình", "route"],
  ["Địa điểm", "map-pin"],
  ["Ngân sách", "wallet"],
  ["Hành lý", "list-checks"],
  ["Tài liệu", "files"],
];
const writable = () => !offline && trip.role !== "viewer";
const path = () => "/api/trips/" + trip.id;
async function openTrip(id, reset = true) {
  trip = offline ? cache()[id] : await api("/api/trips/" + id);
  if (!trip) {
    location.hash = "";
    return;
  }
  if (reset) {
    tab = 0;
    filter = "";
    day = trip.plan.start;
    files = [];
  }
  if (!offline) saveCache([trip]);
  if (tab === 4 && !offline) files = await api(path() + "/docs");
  render();
}
async function change(fn) {
  const p = structuredClone(trip.plan);
  fn(p);
  p.activities = ordered(p.activities);
  trip = await api(path() + "/" + trip.version, p, "PUT");
  saveCache([trip]);
  render();
}
function render() {
  const p = trip.plan,
    edit = writable();
  if (!days(p).includes(day)) day = p.start;
  chrome(`<div class="between toolbar">${btn("home", "Chuyến đi", "arrow-left", "ghost")}<div class="flex">${btn("csv", "Xuất CSV", "download")}${edit && trip.role === "owner" ? btn("share", "Chia sẻ", "users") : ""}${edit ? btn("edit", "", "pencil", "light", "Sửa chuyến đi") : ""}</div></div>
<section class="hero detail" style="--photo:url(/${photo(p)})"><div><span class="pin">${icon("map-pin")} ${esc(p.destination)}</span><h1>${esc(p.title)}</h1><span>${icon("calendar-days")} ${date(p.start)} – ${date(p.end)} &nbsp; · &nbsp; ${days(p).length} ngày ${trip.role === "viewer" ? " · Chỉ xem" : ""}</span></div></section>
${p.description ? `<p>${esc(p.description)}</p>` : ""}<div class="tabs sections">${tabs.map(([n, i], k) => btn("tab:" + k, n, i, k === tab ? "active" : "ghost")).join("")}</div>
${[schedule, saved, finances, packing, documents][tab](p, edit)}`);
}
const del = (cmd) => btn(cmd, "", "trash-2", "ghost danger", "Xóa");
const toolbar = (title, actions = "") =>
  `<div class="between"><h2>${title}</h2><div class="flex">${actions}</div></div>`;
function schedule(p, edit) {
  const acts = p.activities.filter((a) => a.day === day);
  return `<div class="layout"><aside class="panel"><h3>Các ngày</h3>${days(p)
    .map((d, i) =>
      btn(
        "day:" + d,
        "Ngày " + (i + 1) + "  ·  " + date(d).slice(0, 5),
        "calendar",
        day === d ? "active" : "ghost",
      ),
    )
    .join("")}</aside><section class="panel">
${toolbar("Ngày " + (days(p).indexOf(day) + 1), edit ? btn("suggest", "Gợi ý", "sparkles", "mint") + primary("activity", "Hoạt động") : "")}
${acts.length ? acts.map((a, i) => `<div class="item timeline"><strong>${a.start}<small>${a.end}</small></strong><div class="grow"><h3>${esc(a.name)}</h3><small>${esc(a.note)}</small>${clashes(acts, a) ? '<b class="warning">Trùng giờ hoạt động khác</b>' : ""}</div>${edit ? `<div class="flex">${i ? btn("up:" + i, "", "arrow-up", "ghost", "Lên") : ""}${i + 1 < acts.length ? btn("down:" + i, "", "arrow-down", "ghost", "Xuống") : ""}${btn("activity:" + i, "", "pencil", "ghost", "Sửa hoạt động")}${del("remove:" + i)}</div>` : ""}</div>`).join("") : empty("Chưa có hoạt động cho ngày này", "sunrise")}</section></div>`;
}
function placeRows(list, edit, search = false) {
  return (
    list
      .map(
        (x, i) =>
          `<div class="item"><div class="grow"><small>${esc(x.category)}</small><h3>${esc(x.name)}</h3><a target="_blank" rel="noopener" href="https://www.openstreetmap.org/?mlat=${x.lat}&mlon=${x.lng}#map=16/${x.lat}/${x.lng}">${esc(x.address)} ↗</a></div>${edit ? (search ? btn("saveplace:" + places.indexOf(x), "Lưu", "bookmark") : btn("visit:" + i, "Thêm vào lịch", "plus") + del("unplace:" + i)) : ""}</div>`,
      )
      .join("") || empty("Chưa có địa điểm", "map-pin")
  );
}
function saved(p, edit) {
  return `<section class="panel">${toolbar("Đã lưu", edit ? primary("discover", "Tìm địa điểm", "search") : "")}${placeRows(p.places, edit)}</section>`;
}
const meter = (value, max) =>
  `<progress max="${max || 1}" value="${max ? value : 0}"></progress>`;
function finances(p, edit) {
  const b = budget(p);
  return `<div class="layout budget"><section class="panel">${toolbar("Ngân sách", edit ? btn("limits", "", "settings-2", "light", "Thiết lập ngân sách") : "")}<p>Còn lại</p><h2>${money(b.left)}</h2>${meter(b.spent, p.total)}<small>Đã chi ${money(b.spent)} / ${money(p.total)}</small>${b.warning ? `<b class="warning">${b.warning}</b>` : ""}
${categories
  .map((n, i) => {
    const value = p.expenses
      .filter((e) => e.category === i)
      .reduce((s, x) => s + convert(x), 0);
    return `<div class="allocation">${n}<small>${money(value)} / ${money(p.limits[i])}</small>${meter(value, p.limits[i])}</div>`;
  })
  .join("")}</section>
<section class="panel">${toolbar("Chi tiêu", edit ? primary("expense", "Ghi chi") : "")}${p.expenses.map((e, i) => `<div class="item"><div class="grow"><h3>${categories[e.category]}</h3><small>${esc(e.note)} ${esc(p.activities.find((x) => x.id === e.activityId)?.name)}</small></div><b>${money(convert(e))}<small>${e.currency === "VND" ? "" : e.amount + " " + e.currency}</small></b>${edit ? del("uncost:" + i) : ""}</div>`).join("") || empty("Chưa có chi tiêu", "wallet")}</section></div>`;
}
const groups = ["Giấy tờ", "Quần áo", "Thiết bị"];
function packing(p, edit) {
  let count = p.packing.filter((x) => x.isChecked).length;
  return `<section class="panel">${toolbar("Đã chuẩn bị " + count + "/" + p.packing.length, edit ? primary("pack", "Thêm đồ") : "")}${meter(count, p.packing.length)}${btn("toggle", filter ? "Hiện tất cả" : "Chỉ hiện đồ chưa xếp", "filter")}${groups.map((g, k) => `<h3 class="group">${g}</h3>${p.packing.map((x, i) => (x.category !== k || (filter && x.isChecked) ? "" : `<div class="item"><label class="grow flex"><input type="checkbox" data-cmd="check:${i}" ${x.isChecked ? "checked" : ""} ${edit ? "" : "disabled"}><span>${esc(x.name)}</span></label>${edit ? del("unpack:" + i) : ""}</div>`)).join("")}`).join("")}</section>`;
}
function documents(p, edit) {
  return `<section class="panel">${toolbar("Vé và đặt chỗ", edit ? primary("upload", "Tải lên", "upload") : "")}${offline ? empty("Cần kết nối để tải tệp") : files.map((x) => `<div class="item">${icon("file")}<div class="grow">${esc(x.name)}<small>${Math.ceil(x.size / 1024)} KB</small></div>${btn("file:" + x.id, "", "download", "light", "Tải xuống")}${edit ? del("unfile:" + x.id) : ""}</div>`).join("") || empty("Chưa có tài liệu", "files")}</section>`;
}

function download(blob, name) {
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = name;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}
function tripForm(p) {
  dialog(
    p ? "Sửa chuyến đi" : "Tạo chuyến đi",
    field("title", "Tên chuyến đi", p?.title) +
      field("destination", "Điểm đến", p?.destination) +
      row(
        field("start", "Ngày đi", p?.start || today(), "date"),
        field("end", "Ngày về", p?.end || today(2), "date"),
      ) +
      field("description", "Mô tả", p?.description, "text", "") +
      `<div class="covers">${photos.map((x, i) => `<label><input type="radio" name="cover" value="${i}" ${(p?.cover || 0) === i ? "checked" : ""}><img alt="Ảnh bìa ${i + 1}" src="/${x}"></label>`).join("")}</div>` +
      (p && trip.role === "owner"
        ? btn("delete", "Xóa chuyến đi", "trash", "ghost danger")
        : ""),
    async (d) => {
      d.cover = +d.cover;
      if (p) await change((x) => Object.assign(x, d));
      else {
        const t = await api("/api/trips", d);
        location.hash = t.id;
      }
    },
  );
}
function activityForm(a = {}, idx) {
  const p = trip.plan;
  dialog(
    idx == null ? "Thêm hoạt động" : "Sửa hoạt động",
    field("name", "Hoạt động", a.name) +
      field(
        "day",
        "Ngày",
        a.day || day,
        "date",
        `required min="${p.start}" max="${p.end}"`,
      ) +
      row(
        field("start", "Bắt đầu", a.start || "08:00", "time"),
        field("end", "Kết thúc", a.end || "09:00", "time"),
      ) +
      field("note", "Ghi chú", a.note, "text", ""),
    async (d) => {
      await change((x) => {
        const item = { ...d, id: a.id || uid() };
        if (idx == null) x.activities.push(item);
        else x.activities[idx] = item;
      });
      day = d.day;
      tab = 0;
      render();
    },
  );
}
async function share(email, role) {
  trip = await api(path() + "/share", { email, role });
  const token = trip.invitation;
  delete trip.invitation;
  saveCache([trip]);
  render();
  if (token) {
    const link = location.origin + "/#" + trip.id + "/" + token;
    dialog(
      "Đường dẫn mời",
      `<p>Gửi riêng cho ${esc(email)}. Người nhận đăng nhập bằng đúng email để tham gia. Liên kết dùng một lần trong 7 ngày.</p><input readonly value="${esc(link)}">${btn("copy", "Sao chép liên kết", "copy", "primary wide")}`,
    );
  } else toast("Đã cập nhật quyền truy cập");
}
async function action(cmd) {
  const [name, v] = cmd.split(":"),
    i = Number(v),
    p = trip?.plan;
  const idx = p?.activities.indexOf(
    p.activities.filter((x) => x.day === day)[i],
  );
  switch (name) {
    case "close":
      return modal.close();
    case "login":
      return login();
    case "register":
      return login(true);
    case "demo":
      return demo();
    case "eye": {
      const input = $("[name=password]");
      input.type = input.type === "text" ? "password" : "text";
      return;
    }
    case "home":
      page = 1;
      status = "";
      if (location.hash) location.hash = "";
      else await list();
      return;
    case "open":
      modal.close();
      location.hash = v;
      return;
    case "prev":
      page--;
      return list();
    case "next":
      page++;
      return list();
    case "filter":
      status = v;
      page = 1;
      return list();
    case "profile":
      return dialog(
        "Hồ sơ của tôi",
        `<p>${esc(auth.email)}</p>` +
          field("name", "Tên hiển thị", profile.name) +
          select(
            "budget",
            "Mức chi",
            ["Tiết kiệm", "Vừa phải", "Cao cấp"],
            profile.budget,
          ) +
          select(
            "food",
            "Ẩm thực",
            ["Địa phương", "Chay", "Hải sản", "Quốc tế"],
            profile.food,
          ) +
          select(
            "pace",
            "Nhịp độ",
            ["Thư thả", "Cân bằng", "Năng động"],
            profile.pace,
          ) +
          btn("logout", "Đăng xuất", "log-out", "ghost danger"),
        offline
          ? null
          : async (d) => {
              profile = await api("/api/me", d, "PUT");
              saveCache([]);
              trip ? render() : await list();
            },
      );
    case "logout":
      if (!offline) await api("/auth/logout", auth);
      logout();
      return;
    case "alerts":
      if (!offline) alerts = await api("/api/alerts");
      return dialog(
        "Thông báo",
        alerts
          .map((x) => btn("open:" + x.id, x.text, "bell", "light wide"))
          .join("") || empty("Chưa có nhắc nhở", "bell"),
      );
    case "new":
      return tripForm();
    case "edit":
      return tripForm(p);
    case "delete":
      return dialog(
        "Xóa chuyến đi?",
        `<p>${esc(p.title)} sẽ biến mất khỏi danh sách của mọi thành viên.</p>`,
        async () => {
          await api(path() + "/" + trip.version, undefined, "DELETE");
          const c = cache();
          delete c[trip.id];
          localStorage.setItem("travel-cache", JSON.stringify(c));
          location.hash = "";
        },
        "Xác nhận xóa",
      );
    case "share":
      return dialog(
        "Chia sẻ chuyến đi",
        `<p>Nhập email để tạo liên kết mời hoặc thay đổi quyền thành viên.</p>${trip.pending.map((email, k) => `<div class="item"><div class="grow">${esc(email)} · Đang chờ</div>${del("cancel:" + k)}</div>`).join("")}${Object.entries(
          trip.members,
        )
          .map(
            ([email, role], k) =>
              `<div class="item"><div class="grow">${esc(email)} · ${role === "viewer" ? "Xem" : "Sửa"}</div>${del("revoke:" + k)}</div>`,
          )
          .join("")}` +
          field("email", "Email thành viên", "", "email") +
          select("role", "Quyền", ["Chỉ xem", "Chỉnh sửa"]),
        async (d) => {
          await share(d.email, d.role === "Chỉ xem" ? "viewer" : "editor");
        },
        "Tạo lời mời / cập nhật",
      );
    case "copy":
      await navigator.clipboard.writeText($("dialog input").value);
      $("dialog .error").textContent = "Đã sao chép";
      return;
    case "cancel":
      await share(trip.pending[i], "remove");
      return action("share");
    case "revoke":
      await share(Object.keys(trip.members)[i], "remove");
      return action("share");
    case "csv":
      return download(
        new Blob([csv(p)], { type: "text/csv;charset=utf-8" }),
        "TravelMate.csv",
      );
    case "tab":
      tab = i;
      if (tab === 4 && !offline) files = await api(path() + "/docs");
      return render();
    case "day":
      day = v;
      return render();
    case "activity":
      return activityForm(p.activities[idx], v === undefined ? null : idx);
    case "remove":
      return change((x) => {
        const [removed] = x.activities.splice(idx, 1);
        for (const e of x.expenses)
          if (e.activityId === removed.id) e.activityId = null;
      });
    case "up":
    case "down":
      return change((x) => {
        const other = x.activities.indexOf(
          x.activities.filter((a) => a.day === day)[
            i + (name === "up" ? -1 : 1)
          ],
        );
        [x.activities[idx], x.activities[other]] = [
          x.activities[other],
          x.activities[idx],
        ];
      });
    case "suggest":
      ideas = suggest(p, profile);
      return dialog(
        "Gợi ý lịch trình",
        `<p>${esc([profile.budget, profile.food, profile.pace].join(" · "))}</p>${primary("accept", "Thêm tất cả", "check-check")}${ideas.map((a, k) => `<div class="item"><div class="grow"><small>${date(a.day)} · ${a.start} – ${a.end}</small><b>${esc(a.name)}</b><small>${esc(a.note)}</small></div>${btn("idea:" + k, "Sửa & thêm", "plus")}</div>`).join("")}`,
      );
    case "idea":
      return activityForm(ideas[i]);
    case "accept":
      await change((x) =>
        x.activities.push(...ideas.map((a) => ({ ...a, id: uid() }))),
      );
      modal.close();
      return;
    case "discover": {
      dialog(
        "Khám phá địa điểm",
        `<p>Danh mục mẫu tại Việt Nam${trip ? "" : " · Mở một chuyến đi để lưu địa điểm"}</p><input id="query" type="search" placeholder="Tìm theo tên, thành phố, loại…" aria-label="Tìm địa điểm"><div id="results"></div>`,
      );
      const search = () => {
        $("#results").innerHTML = placeRows(
          places.filter((x) =>
            normalize(x.name + " " + x.address + " " + x.category).includes(
              normalize($("#query").value),
            ),
          ),
          trip && writable(),
          true,
        );
        paint();
      };
      $("#query").oninput = search;
      return search();
    }
    case "saveplace":
      if (p.places.some((x) => x.name === places[i].name))
        throw Error("Địa điểm đã lưu");
      await change((x) => x.places.push(places[i]));
      modal.close();
      tab = 1;
      return render();
    case "visit":
      return activityForm({
        name: p.places[i].name,
        note: p.places[i].address,
      });
    case "unplace":
      return change((x) => x.places.splice(i, 1));
    case "limits":
      return dialog(
        "Thiết lập ngân sách",
        field(
          "total",
          "Tổng ngân sách (₫)",
          p.total,
          "number",
          'min="0" required',
        ) +
          categories
            .map((n, k) =>
              field("l" + k, n, p.limits[k], "number", 'min="0" required'),
            )
            .join(""),
        (d) =>
          change((x) => {
            x.total = +d.total;
            x.limits = categories.map((_, k) => +d["l" + k]);
          }),
      );
    case "expense":
      return dialog(
        "Ghi chi tiêu",
        row(
          field(
            "amount",
            "Số tiền",
            "",
            "number",
            'required min="0.01" step="0.01"',
          ),
          select("currency", "Tiền tệ", Object.keys(rates)),
        ) +
          "<small>Tỷ giá mẫu · 1 USD = 25.500 ₫ · 1 EUR = 28.000 ₫</small>" +
          select("category", "Hạng mục", categories, 0, true) +
          select(
            "activity",
            "Hoạt động",
            [
              "Cả chuyến đi",
              ...p.activities.map((a) => date(a.day) + " · " + a.name),
            ],
            0,
            true,
          ) +
          field("note", "Ghi chú", "", "text", ""),
        (d) =>
          change((x) =>
            x.expenses.push({
              amount: +d.amount,
              currency: d.currency,
              category: +d.category,
              activityId: p.activities[+d.activity - 1]?.id,
              note: d.note,
            }),
          ),
      );
    case "uncost":
      return change((x) => x.expenses.splice(i, 1));
    case "pack":
      return dialog(
        "Thêm hành lý",
        field("name", "Tên vật dụng") +
          select("category", "Nhóm", groups, 0, true),
        (d) =>
          change((x) =>
            x.packing.push({
              name: d.name,
              category: +d.category,
              isChecked: false,
            }),
          ),
      );
    case "check":
      return change((x) => (x.packing[i].isChecked = !x.packing[i].isChecked));
    case "toggle":
      filter = !filter;
      return render();
    case "unpack":
      return change((x) => x.packing.splice(i, 1));
    case "upload":
      return dialog(
        "Tải tài liệu",
        field(
          "file",
          "PDF, PNG hoặc JPEG · tối đa 5 MB",
          "",
          "file",
          'required accept=".png,.jpg,.jpeg,.pdf"',
        ),
        async (d) => {
          const f = new FormData();
          f.append("file", d.file);
          await api(path() + "/docs", f);
          await action("tab:4");
        },
      );
    case "file":
      return download(
        await api(path() + "/docs/" + v),
        files.find((x) => x.id === v).name,
      );
    case "unfile":
      await api(path() + "/docs/" + v, undefined, "DELETE");
      return action("tab:4");
  }
}
document.addEventListener("click", (e) => {
  const b = e.target.closest("[data-cmd]");
  if (!b) return;
  safe(async () => {
    b.disabled = true;
    try {
      await action(b.dataset.cmd);
    } finally {
      b.disabled = false;
    }
  });
});
async function route() {
  modal.close();
  if (!auth) return login();
  if (location.hash.length > 1) {
    try {
      const [id, token] = location.hash.slice(1).split("/");
      if (!/^[a-f0-9]{32}$/.test(id)) throw Error("Liên kết không hợp lệ");
      if (token) {
        await api("/api/trips/" + id + "/accept", { token }).catch(() => {
          throw Error("Lời mời đã hết hạn, đã dùng hoặc không đúng tài khoản");
        });
        history.replaceState(null, "", "/#" + id);
      }
      await openTrip(id);
    } catch (e) {
      history.replaceState(null, "", "/");
      await list();
      toast(e.message);
    }
  } else await list();
}
async function start() {
  if (!auth) return login();
  if (!offline) {
    try {
      profile = await api("/api/me");
      alerts = await api("/api/alerts");
      const existing = Object.keys(cache());
      if (existing.length) {
        const fresh = {};
        for (const id of existing) {
          try {
            const t = await api("/api/trips/" + id);
            fresh[id] = { ...t, members: null, pending: null };
          } catch (e) {
            if (e instanceof TypeError) throw e;
          }
        }
        localStorage.setItem("travel-cache", JSON.stringify(fresh));
      }
    } catch (e) {
      if (!(e instanceof TypeError)) throw e;
      offline = true;
    }
  }
  if (offline)
    profile = JSON.parse(localStorage.getItem("travel-profile") || "null");
  if (!profile) return login();
  await route();
}
window.onhashchange = () => safe(route);
window.ononline = () => {
  offline = false;
  safe(start);
};
window.onoffline = () => {
  offline = true;
  safe(start);
};
setInterval(() => {
  if (auth && !offline)
    safe(async () => {
      alerts = await api("/api/alerts");
      $("[data-cmd=alerts]")?.classList.toggle("dot", alerts.length > 0);
    });
}, 30000);
if ("serviceWorker" in navigator) navigator.serviceWorker.register("/sw.js");
safe(start);
