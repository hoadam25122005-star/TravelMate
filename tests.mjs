import { spawn } from "node:child_process";
import assert from "node:assert/strict";
import { mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
const base = "http://127.0.0.1:5838";
const release = process.env.RELEASE === "1";
const server = spawn(
  release
    ? join(process.cwd(), "bin/TravelMate-Windows/TravelMate.exe")
    : "dotnet",
  [...(release ? [] : ["bin/Debug/net10.0/TravelMate.dll"]), "--urls", base],
  {
    cwd: release ? "bin/TravelMate-Windows" : ".",
    env: {
      ...process.env,
      TRAVEL_DATA: mkdtempSync(join(tmpdir(), "travel-")),
    },
  },
);
server.stdout.on("data", (d) => {
  if (String(d).includes("Error")) console.log(String(d).slice(0, 500));
});
server.stderr.pipe(process.stderr);
try {
  for (let i = 0; i < 100; i++) {
    if (await fetch(base + "/health").catch(() => false)) break;
    await new Promise((r) => setTimeout(r, 100));
  }
  let auth;
  async function req(url, data, status = 200, method = data ? "POST" : "GET") {
    let r = await fetch(base + url, {
      method,
      headers: {
        "Content-Type": "application/json",
        Authorization: "Bearer " + auth?.accessToken,
      },
      body: data && JSON.stringify(data),
    });
    let s = await r.text();
    assert.equal(r.status, status, url + " " + s.slice(0, 200));
    return s && JSON.parse(s);
  }
  const creds = { email: "tester@example.org", password: "beautiful" };
  await req("/api/me", null, 401);
  await req("/auth/register", { ...creds, email: "bad" }, 400);
  auth = await req("/auth/register", creds);
  await req("/auth/login", { ...creds, password: "wrong123" }, 401);
  const session = await req("/auth/login", creds);
  auth = await req("/auth/refresh", session);
  await req("/auth/refresh", session, 401);
  console.log("01 PASS");
  let profile = { ...(await req("/api/me")), name: "Lan", food: "Chay" };
  await req("/api/me", profile, 200, "PUT");
  assert.deepEqual(await req("/api/me"), profile);
  console.log("02 PASS");

  const data = {
    title: "Hạ Long",
    destination: "Quảng Ninh",
    start: "2027-01-01",
    end: "2027-01-04",
  };
  await req("/api/trips", { ...data, end: "2026-02-02" }, 400);
  let trip = await req("/api/trips", data);
  const url = "/api/trips/" + trip.id;
  const update = async (p, status = 200) => {
    let r = await req(url + "/" + trip.version, p, status, "PUT");
    if (status === 200) trip = r;
  };
  assert.equal(trip.role, "owner");
  console.log("03 PASS");
  await update({ ...trip.plan, title: "Biển" });
  await req(url + "/1", data, 409, "PUT");
  const past = await req("/api/trips", {
    ...data,
    start: "2020-01-01",
    end: "2020-01-01",
  });
  assert(
    (await req("/api/trips?status=completed")).items.some(
      (x) => x.id === past.id,
    ),
  );
  await req("/api/trips/" + past.id + "/1", null, 200, "DELETE");
  assert.equal((await req("/api/trips")).total, 1);
  assert.equal((await req("/api/trips?page=2")).items.length, 0);
  console.log("04 PASS");

  const a = {
    id: "1",
    day: data.start,
    name: "Tắm biển",
    start: "08:00",
    end: "10:00",
    orderIndex: 0,
  };
  await update({ ...trip.plan, activities: [{ ...a, end: "07:00" }] }, 400);
  await update({ ...trip.plan, activities: [a] });
  assert.equal((await req(url)).plan.activities.length, 1);
  console.log("05 PASS");
  const b = { ...a, id: "2", name: "Ăn sáng" };
  await update({ ...trip.plan, activities: [a, b] }, 400);
  await update({ ...trip.plan, activities: [b, { ...a, orderIndex: 1 }] });
  assert.equal((await req(url)).plan.activities[0].id, "2");
  console.log("06 PASS");

  const { clashes, suggest, ordered, places } =
    await import("./wwwroot/domain.mjs");
  assert(clashes([a, b], a));
  assert(!clashes([{ ...b, start: "10:00" }], a));
  console.log("07 PASS");
  let ideas = suggest(trip.plan, profile);
  assert.equal(ideas.length, 12);
  assert(ideas[1].name.includes("Chay"));
  assert.equal(suggest(trip.plan, { ...profile, pace: "Thư thả" }).length, 8);
  console.log("08 PASS");
  await update({
    ...trip.plan,
    activities: ordered(ideas.map((x, i) => ({ ...x, id: String(i) }))),
  });
  assert.equal(trip.plan.activities.length, 12);
  await update({
    ...trip.plan,
    activities: ordered([{ ...a, day: data.end, name: "Đổi ngày" }]),
  });
  assert.equal(trip.plan.activities[0].day, data.end);
  console.log("09 PASS");
  await update({ ...trip.plan, places: [places[0]] });
  assert.equal((await req(url)).plan.places[0].lat, 20.95);
  console.log("10 PASS");
  await update(
    { ...trip.plan, total: 100000, limits: [30000, 40000, 40000, 0] },
    400,
  );
  await update({
    ...trip.plan,
    total: 100000,
    limits: [30000, 40000, 10000, 20000],
  });
  console.log("11 PASS");
  const cost = {
    amount: 4,
    currency: "USD",
    activityId: "1",
    category: 0,
    note: "Bữa trưa",
  };
  await update({ ...trip.plan, expenses: [{ ...cost, amount: 0 }] }, 400);
  await update({ ...trip.plan, expenses: [cost] });
  console.log("12 PASS");

  const { budget, csv } = await import("./wwwroot/domain.mjs");
  assert.equal(budget(trip.plan).left, -2000);
  assert(budget(trip.plan).warning.includes("vượt"));
  assert(budget({ ...trip.plan, total: 120000 }).warning.includes("80%"));
  console.log("13 PASS");
  await update({
    ...trip.plan,
    packing: [{ name: "Hộ chiếu", category: 0, isChecked: true }],
  });
  assert((await req(url)).plan.packing[0].isChecked);
  console.log("14 PASS");
  assert(
    csv(trip.plan).includes("102000") && csv(trip.plan).includes("Đổi ngày"),
  );
  console.log("17 PASS");

  const owner = auth,
    friend = await req("/auth/register", {
      ...creds,
      email: "friend@example.org",
    });
  const share = async (role) => {
    auth = owner;
    trip = await req(url + "/share", { email: friend.email, role });
    auth = friend;
    if (trip.invitation) {
      const token = trip.invitation;
      await req(url + "/accept", { token: "bad" }, 403);
      trip = await req(url + "/accept", { token });
      await req(url + "/accept", { token }, 403);
    }
  };
  auth = friend;
  await req(url, null, 404);
  await share("viewer");
  assert.equal((await req(url)).role, "viewer");
  await update(trip.plan, 403);
  await share("editor");
  await update({ ...trip.plan, title: "Chuyến đi chung" });
  await req(url + "/" + trip.version, null, 403, "DELETE");
  await share("remove");
  await req(url, null, 404);
  auth = owner;
  console.log("15 PASS");
  const upload = async (body) => {
    let form = new FormData();
    form.append(
      "file",
      new Blob([body], { type: "application/pdf" }),
      "ticket.pdf",
    );
    return fetch(base + url + "/docs", {
      method: "POST",
      body: form,
      headers: { Authorization: "Bearer " + auth.accessToken },
    });
  };
  assert.equal((await upload("bad content")).status, 400);
  const file = await (await upload("%PDF-1.4\n%%EOF")).json();
  assert.equal((await req(url + "/docs"))[0].name, "ticket.pdf");
  await req(url + "/docs/" + file.id, null, 200, "DELETE");
  console.log("16 PASS");

  if (!process.env.UI_ONLY) {
    const tomorrow = new Date(Date.now() + 31 * 3600000)
      .toISOString()
      .slice(0, 10);
    const soon = new Date(Date.now() + 7.5 * 3600000).toISOString();
    const start = soon.slice(11, 16);
    const nowActivity = {
      ...a,
      day: soon.slice(0, 10),
      start,
      end:
        start === "23:59"
          ? "23:59"
          : new Date(Date.parse(soon) + 60000).toISOString().slice(11, 16),
      name: "Sắp đến giờ",
    };
    if (start !== "23:59")
      await req("/api/trips", {
        ...data,
        start: nowActivity.day,
        end: nowActivity.day,
        activities: [nowActivity],
      });
    await req("/api/trips", { ...data, start: tomorrow, end: tomorrow });
    for (
      let i = 0;
      i < 14 &&
      !(await req("/api/alerts")).some(
        (a) => a.text.includes("Ngày mai") && a.text.includes("Hạ Long"),
      );
      i++
    )
      await new Promise((r) => setTimeout(r, 1000));
    assert((await req("/api/alerts")).some((a) => a.text.includes("Ngày mai")));
    if (start !== "23:59")
      assert(
        (await req("/api/alerts")).some((a) => a.text.includes("Sắp đến giờ")),
      );
    console.log("18 PASS");
    assert.equal((await fetch(base + "/health")).status, 200);
    console.log("20 health PASS");
  }
  const { browserTest } = await import("./browser.mjs");
  await browserTest(base);
} finally {
  server.kill();
}
