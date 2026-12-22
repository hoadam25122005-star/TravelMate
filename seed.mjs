import { places, suggest, ordered, budget } from "./wwwroot/domain.mjs";
import { readFile } from "node:fs/promises";
import assert from "node:assert/strict";

// Local test data only. Run with node seed.mjs while TravelMate is running.
const account = { email: "demo@travelmate.test", password: "TravelMate@2026" };
const profile = {
  name: "Nguyễn Minh Anh",
  food: "Địa phương",
  pace: "Cân bằng",
  budget: "Vừa phải",
};
let session;
async function api(path, data, method = data ? "POST" : "GET") {
  const headers = {};
  if (session) headers.Authorization = "Bearer " + session.accessToken;
  const multipart = data instanceof FormData;
  if (!multipart) headers["Content-Type"] = "application/json";
  const res = await fetch("http://localhost:5080" + path, {
    method,
    headers,
    redirect: "error",
    body: multipart ? data : JSON.stringify(data),
  });
  if (!res.ok)
    throw Object.assign(new Error(path + " " + res.status), {
      status: res.status,
    });
  return res.json().catch(() => null);
}
const date = (offset) =>
  new Date(Date.now() + 7 * 3600000 + offset * 86400000)
    .toISOString()
    .slice(0, 10);
const samples = [
  [
    "Du thuyền trên vịnh Hạ Long",
    "Hạ Long",
    1,
    0,
    [0, 1, 2, 3],
    6000000,
    "Khám phá vịnh, ghé bảo tàng và thưởng thức chả mực.",
  ],
  [
    "Đà Nẵng và phố cổ Hội An",
    "Đà Nẵng",
    -1,
    1,
    [8, 7, 9],
    3500000,
    "Tắm biển Mỹ Khê, dạo cầu Rồng và thăm phố cổ.",
  ],
  [
    "Ba ngày ở Đà Lạt",
    "Đà Lạt",
    -21,
    2,
    [11],
    2500000,
    "Dạo quanh hồ Xuân Hương và khám phá chợ đêm.",
  ],
];
try {
  try {
    session = await api("/auth/login", account);
  } catch (e) {
    if (e.status !== 401) throw e;
    session = await api("/auth/register", account);
    await api("/api/me", profile, "PUT");
  }
  const existing = (await api("/api/trips")).items;
  for (const [
    title,
    destination,
    offset,
    cover,
    indices,
    total,
    description,
  ] of samples) {
    if (existing.some((t) => t.plan.title === title)) continue;
    const plan = {
      title,
      destination,
      cover,
      description,
      start: date(offset),
      end: date(offset + 2),
      places: [],
      total,
      limits: [0.25, 0.25, 0.4, 0.1].map((r) => Math.round(total * r)),
    };
    plan.activities = ordered(
      suggest(plan, profile).map((a) => ({ ...a, id: crypto.randomUUID() })),
    );
    plan.places = indices.map((i) => places[i]);
    if (cover === 1) plan.activities[6].name = "Tham quan Chùa Cầu ở Hội An";
    plan.packing = [
      "Căn cước",
      "Vé xe",
      "Áo khoác",
      "Giày đi bộ",
      "Sạc dự phòng",
      "Máy ảnh",
    ].map((name, i) => ({
      name,
      category: Math.floor(i / 2),
      isChecked: offset < -1 || i < (offset < 0 ? 5 : 2),
    }));
    plan.expenses = [
      {
        amount: 1500000,
        currency: "VND",
        category: 2,
        note: "Đặt phòng hai đêm",
      },
      { amount: 900000, currency: "VND", category: 1, note: "Vé xe khứ hồi" },
      {
        amount: 250000,
        currency: "VND",
        category: 3,
        note: "Vé tham quan",
        activityId: plan.activities[0].id,
      },
      {
        amount: 12,
        currency: "USD",
        category: 0,
        note: "Bữa trưa",
        activityId: plan.activities[1].id,
      },
    ].slice(0, offset > 0 ? 2 : 4);
    const trip = await api("/api/trips", plan);
    const form = new FormData();
    const image = await readFile(
      "wwwroot/" + ["bay", "city", "lake"][cover] + ".jpg",
    );
    form.append(
      "file",
      new Blob([image], { type: "image/jpeg" }),
      "Anh-minh-hoa.jpg",
    );
    await api("/api/trips/" + trip.id + "/docs", form);
  }
  await api("/auth/logout", session);
  session = await api("/auth/login", account);
  console.log((await api("/api/me")).name);
  const trips = (await api("/api/trips")).items;
  for (const [title] of samples) {
    const t = trips.find((t) => t.plan.title === title);
    assert(t);
    const p = t.plan;
    const docs = await api("/api/trips/" + t.id + "/docs");
    console.log(
      title,
      p.activities.length,
      p.places.length,
      p.expenses.length,
      p.packing.length,
      docs.length,
      budget(p).warning,
    );
  }
} finally {
  if (session) await api("/auth/logout", session);
}
