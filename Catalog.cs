namespace TravelMate;

public static class Catalog
{
    private static readonly Place[] Places =
    [
        new("han-1", "Hà Nội", "Hồ Hoàn Kiếm", "sight", "Hoàn Kiếm, Hà Nội", 21.0287, 105.8523),
        new("han-2", "Hà Nội", "Văn Miếu – Quốc Tử Giám", "sight", "58 Quốc Tử Giám, Hà Nội", 21.0296, 105.8355),
        new("han-3", "Hà Nội", "Phở Gia Truyền", "food", "49 Bát Đàn, Hà Nội", 21.0333, 105.8473),
        new("han-4", "Hà Nội", "Khách sạn khu Phố Cổ", "lodging", "Hoàn Kiếm, Hà Nội", 21.0341, 105.8503),
        new("dad-1", "Đà Nẵng", "Bãi biển Mỹ Khê", "sight", "Võ Nguyên Giáp, Đà Nẵng", 16.0527, 108.2491),
        new("dad-2", "Đà Nẵng", "Cầu Rồng", "sight", "Sông Hàn, Đà Nẵng", 16.0611, 108.2270),
        new("dad-3", "Đà Nẵng", "Chợ Cồn", "food", "290 Hùng Vương, Đà Nẵng", 16.0676, 108.2147),
        new("dad-4", "Đà Nẵng", "Khách sạn khu Mỹ Khê", "lodging", "Sơn Trà, Đà Nẵng", 16.0591, 108.2465),
        new("sgn-1", "TP. Hồ Chí Minh", "Bưu điện Trung tâm", "sight", "2 Công xã Paris, TP. Hồ Chí Minh", 10.7798, 106.6999),
        new("sgn-2", "TP. Hồ Chí Minh", "Chợ Bến Thành", "food", "Quận 1, TP. Hồ Chí Minh", 10.7726, 106.6980),
        new("sgn-3", "TP. Hồ Chí Minh", "Dinh Độc Lập", "sight", "135 Nam Kỳ Khởi Nghĩa, TP. Hồ Chí Minh", 10.7770, 106.6954),
        new("sgn-4", "TP. Hồ Chí Minh", "Khách sạn khu Bến Thành", "lodging", "Quận 1, TP. Hồ Chí Minh", 10.7721, 106.6963),
        new("dla-1", "Đà Lạt", "Hồ Xuân Hương", "sight", "Trung tâm Đà Lạt, Lâm Đồng", 11.9420, 108.4456),
        new("dla-2", "Đà Lạt", "Chợ Đà Lạt", "food", "Nguyễn Thị Minh Khai, Đà Lạt", 11.9427, 108.4382),
        new("dla-3", "Đà Lạt", "Ga Đà Lạt", "sight", "1 Quang Trung, Đà Lạt", 11.9407, 108.4542),
        new("dla-4", "Đà Lạt", "Khách sạn ven Hồ Xuân Hương", "lodging", "Trung tâm Đà Lạt, Lâm Đồng", 11.9401, 108.4435)
    ];

    public static Place Get(string id) => Places.FirstOrDefault(p => p.Id == id) ??
        throw new ApiError(404, "Không tìm thấy địa điểm.");

    public static Place[] Search(string? query, string? category)
    {
        var words = TripRules.Searchable(TripRules.Optional(query, 150, "Từ khóa"))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Places.Where(p => string.IsNullOrEmpty(category) || p.Category == category)
            .Where(p =>
            {
                var searchable = TripRules.Searchable($"{p.City} {p.Name} {p.Address}");
                return words.All(word => searchable.Contains(word, StringComparison.Ordinal));
            }).ToArray();
    }

    public static List<ActivityInput> Suggest(Trip trip, Preferences preferences, int days)
    {
        var city = TripRules.Searchable(trip.Destination);
        var places = Places.Where(p => city.Contains(TripRules.Searchable(p.City), StringComparison.Ordinal) ||
            (p.Id.StartsWith("sgn-") && (city.Contains("sai gon") || city.Contains("ho chi minh")))).ToArray();
        var sights = places.Where(p => p.Category == "sight").ToArray();
        var food = places.FirstOrDefault(p => p.Category == "food");
        var result = new List<ActivityInput>();
        var dailyBudget = preferences.Budget > 0 ? preferences.Budget / days : 0;
        var budgetNote = dailyBudget > 0 ? $"Ngân sách tham khảo mỗi ngày: {dailyBudget:N0} VND." : "";
        for (var i = 0; i < days; i++)
        {
            var date = trip.StartDate.AddDays(i);
            var sight = i < sights.Length ? sights[i] : null;
            var morning = preferences.Pace == "relaxed" ? 10 : 9;
            result.Add(new(date, new(morning, 0), new(11, 30), sight?.Name ??
                (i == 0 ? $"Dạo quanh trung tâm {trip.Destination}" : "Khám phá một khu phố mới"), budgetNote, sight?.Id));
            var lunch = preferences.Cuisine.Length > 0 ? $"Thưởng thức {preferences.Cuisine}" : food?.Name ?? "Thử món địa phương";
            result.Add(new(date, new(12, 0), new(13, 30), lunch, budgetNote, food?.Id));
            if (preferences.Pace != "relaxed")
            {
                var lowBudget = dailyBudget is > 0 and <= 350_000;
                result.Add(new(date, new(15, 0), new(16, 30), lowBudget ? "Dạo công viên hoặc không gian công cộng" :
                    "Ghé một điểm văn hóa tại địa phương", budgetNote, null));
            }
            if (preferences.Pace == "active")
                result.Add(new(date, new(18, 30), new(20, 0), "Dạo chợ đêm hoặc tuyến phố đi bộ", budgetNote, null));
        }
        return result;
    }
}
