export function clashes(items, a) {
  return items.some(
    (b) =>
      b.id !== a.id && a.day === b.day && a.start < b.end && a.end > b.start,
  );
}
export const places = [
  ["Vịnh Hạ Long", "Bãi Cháy, Hạ Long", 20.95, 107.06, "Tham quan"],
  [
    "Bảo tàng Quảng Ninh",
    "Trần Quốc Nghiễn, Hạ Long",
    20.95,
    107.1,
    "Tham quan",
  ],
  ["Chả mực Hạ Long", "Chợ Hạ Long 1, Bạch Đằng", 20.95, 107.084, "Ăn uống"],
  ["Wyndham Legend", "12 Hạ Long, Bãi Cháy", 20.957, 107.061, "Lưu trú"],
  ["Hồ Hoàn Kiếm", "Hoàn Kiếm, Hà Nội", 21.028, 105.852, "Tham quan"],
  ["Phở Thìn", "13 Lò Đúc, Hà Nội", 21.013, 105.858, "Ăn uống"],
  ["Metropole", "15 Ngô Quyền, Hà Nội", 21.025, 105.856, "Lưu trú"],
  ["Cầu Rồng", "Đà Nẵng", 16.061, 108.227, "Tham quan"],
  ["Biển Mỹ Khê", "Võ Nguyên Giáp, Đà Nẵng", 16.056, 108.248, "Tham quan"],
  ["Chùa Cầu", "Nguyễn Thị Minh Khai, Hội An", 15.877, 108.326, "Tham quan"],
  ["Chợ Bến Thành", "Quận 1, TP Hồ Chí Minh", 10.772, 106.698, "Tham quan"],
  ["Hồ Xuân Hương", "Đà Lạt", 11.942, 108.444, "Tham quan"],
].map(([name, address, lat, lng, category]) => ({
  name,
  address,
  lat,
  lng,
  category,
}));
export const normalize = (s) =>
  s.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase().replaceAll("đ", "d");
export function days(p) {
  let result = [];
  for (let t = Date.parse(p.start); t <= Date.parse(p.end); t += 86400000)
    result.push(new Date(t).toISOString().slice(0, 10));
  return result;
}
export function suggest(p, user) {
  const nearby = [
    ...p.places,
    ...places.filter((x) =>
      normalize(x.address + " " + x.name).includes(normalize(p.destination)),
    ),
  ].filter((x) => x.category === "Tham quan");
  return days(p).flatMap((day, i) => {
    const list = [];
    function add(name, start, end, note) {
      list.push({ name, start, end, day, note });
    }
    const themes = [
      "Dạo khu trung tâm",
      "Khám phá chợ địa phương",
      "Đi bộ ngắm cảnh",
      "Thăm làng nghề",
      "Ghé bảo tàng",
    ];
    add(
      nearby[i]?.name || themes[i % themes.length] + " · " + p.destination,
      user.pace === "Thư thả" ? "09:30" : "08:00",
      "11:00",
      nearby[i]?.address || "Mang nước và giày đi bộ",
    );
    add(
      "Bữa trưa · " + user.food,
      "11:30",
      "13:00",
      { "Tiết kiệm": "Quán bình dân", "Cao cấp": "Nhà hàng có đặt bàn" }[
        user.budget
      ] || "Quán được người địa phương yêu thích",
    );
    if (user.pace !== "Thư thả")
      add(
        ["Cà phê ngắm phố", "Thử làm đồ thủ công", "Săn ảnh hoàng hôn"][i % 3],
        "15:30",
        "17:30",
        p.destination,
      );
    if (user.pace === "Năng động")
      add("Khám phá phố đêm", "19:00", "21:00", p.destination);
    return list;
  });
}
export function ordered(items) {
  const counts = {};
  return items.map((a) => ({
    ...a,
    orderIndex: (counts[a.day] = (counts[a.day] || 0) + 1) - 1,
  }));
}

export const rates = { VND: 1, USD: 25500, EUR: 28000 };
export const categories = ["Ăn uống", "Di chuyển", "Lưu trú", "Vé"];
export const convert = (e) => Math.round(e.amount * rates[e.currency]);
export function budget(p) {
  let spent = p.expenses.reduce((s, e) => s + convert(e), 0);
  return {
    spent,
    left: p.total - spent,
    warning: !p.total
      ? ""
      : spent >= p.total
        ? "Đã chạm hoặc vượt ngân sách"
        : spent >= p.total * 0.8
          ? "Đã dùng từ 80% ngân sách"
          : "",
  };
}
export function csv(p) {
  let rows = [
    ["Ngày", "Bắt đầu", "Kết thúc", "Hoạt động", "Ghi chú"],
    ...p.activities
      .toSorted(
        (a, b) => a.day.localeCompare(b.day) || a.orderIndex - b.orderIndex,
      )
      .map((a) => [a.day, a.start, a.end, a.name, a.note]),
    [],
    ["Loại", "Số tiền", "Tiền tệ", "Quy đổi VND", "Ghi chú", "Hoạt động"],
    ...p.expenses.map((e) => [
      categories[e.category],
      e.amount,
      e.currency,
      convert(e),
      e.note,
      p.activities.find((a) => a.id === e.activityId)?.name,
    ]),
    ["Tổng chi (VND)", budget(p).spent],
  ];
  return (
    "\ufeff" +
    rows
      .map((row) =>
        row
          .map(
            (x) =>
              '"' +
              String(x ?? "")
                .replace(/^([\s]*[=+@-])/, "'$1")
                .replaceAll('"', '""') +
              '"',
          )
          .join(","),
      )
      .join("\r\n")
  );
}
