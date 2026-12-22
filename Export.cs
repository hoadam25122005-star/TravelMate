using System.Globalization;
using System.Text;
using SkiaSharp;

namespace TravelMate;

public static class Export
{
    private static readonly string[] Columns =
        ["Loại", "Ngày", "Bắt đầu", "Kết thúc", "Nội dung", "Ghi chú", "Hạng mục", "Số tiền", "Loại tiền", "Quy đổi", "Đơn vị quy đổi"];
    private static readonly Dictionary<string, string> Labels = new()
    {
        ["food"] = "Ăn uống", ["transport"] = "Di chuyển", ["lodging"] = "Lưu trú", ["tickets"] = "Vé", ["other"] = "Khác"
    };

    public static void MapExport(this RouteGroupBuilder api)
    {
        api.MapGet("/trips/{id:guid}/export/{format}", (Guid id, string format, Store store, HttpContext http) =>
        {
            var trip = TripRules.Read(store, http, id, t => t);
            var activities = trip.Activities.OrderBy(a => a.Date).ThenBy(a => a.OrderIndex).ToArray();
            var expenses = trip.Expenses.OrderBy(e => e.Date).ToArray();
            var currency = trip.Budget.Currency;
            var spent = expenses.Sum(e => TripRules.Converted(e, currency));
            return format switch
            {
                "csv" => Results.File(Csv(trip, activities, expenses, spent), "text/csv; charset=utf-8", "travelmate.csv"),
                "pdf" => Results.File(Pdf(trip, activities, expenses, spent), "application/pdf", "travelmate.pdf"),
                _ => throw new ApiError(404, "Định dạng xuất không được hỗ trợ.")
            };
        });
    }

    private static byte[] Csv(Trip trip, Activity[] activities, Expense[] expenses, decimal spent)
    {
        var csv = new StringBuilder();
        Add(Columns);
        Add(["Chuyến đi", Day(trip.StartDate), "", "", trip.Name, trip.Destination, "", "", "", "", ""]);
        foreach (var a in activities)
            Add(["Hoạt động", Day(a.Date), Time(a.Start), Time(a.End), a.Title, a.Notes, "", "", "", "", ""]);
        foreach (var e in expenses)
            Add(["Chi tiêu", Day(e.Date), "", "", activities.FirstOrDefault(a => a.Id == e.ActivityId)?.Title ?? "",
                e.Notes, Labels[e.Category], Number(e.Amount), e.Currency,
                Number(TripRules.Converted(e, trip.Budget.Currency)), trip.Budget.Currency]);
        Add(["Ngân sách", "", "", "", "", "", "", Number(trip.Budget.Total), trip.Budget.Currency, "", ""]);
        Add(["Đã chi", "", "", "", "", "", "", Number(spent), trip.Budget.Currency, "", ""]);
        Add(["Còn lại", "", "", "", "", "", "", Number(trip.Budget.Total - spent), trip.Budget.Currency, "", ""]);
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();

        void Add(string[] row) => csv.AppendJoin(',', row.Select(Cell)).Append("\r\n");
    }

    private static string Cell(string value)
    {
        var trimmed = value.TrimStart();
        if (trimmed.Length > 0 && "=+-@＝＋－＠".Contains(trimmed[0]) &&
            !decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out _))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static byte[] Pdf(Trip trip, Activity[] activities, Expense[] expenses, decimal spent)
    {
        using var buffer = new MemoryStream();
        using var document = SKDocument.CreatePdf(buffer);
        using var typeface = SKFontManager.Default.MatchCharacter('ệ') ?? SKTypeface.Default;
        using var font = new SKFont(typeface, 11);
        using var paint = new SKPaint { Color = new(27, 42, 51), IsAntialias = true };
        SKCanvas? page = null;
        var y = 0f;
        var count = 0;
        var currency = trip.Budget.Currency;
        Line(trip.Name, 24);
        Line($"{trip.Destination}  ·  {Day(trip.StartDate)} – {Day(trip.EndDate)}");
        if (trip.Description.Length > 0) Line(trip.Description);
        Line("Lịch trình", 16);
        foreach (var a in activities)
            Line($"{Day(a.Date)}  {Time(a.Start)}–{Time(a.End)}  {a.Title}" +
                (a.Notes.Length == 0 ? "" : $"  ·  {a.Notes}"));
        Line("Chi phí", 16);
        Line($"Ngân sách: {Number(trip.Budget.Total)} {currency}   Đã chi: {Number(spent)} {currency}   Còn lại: {Number(trip.Budget.Total - spent)} {currency}");
        foreach (var e in expenses)
            Line($"{Day(e.Date)}  {Labels[e.Category]}  {Number(e.Amount)} {e.Currency}  " +
                $"({Number(TripRules.Converted(e, currency))} {currency})  {e.Notes}");
        EndPage();
        document.Close();
        return buffer.ToArray();

        void EndPage()
        {
            if (page is null) return;
            font.Size = 9;
            page.DrawText($"TravelMate  ·  {count}", 40, 816, SKTextAlign.Left, font, paint);
            document.EndPage();
        }

        void Line(string text, float size = 11)
        {
            var line = new StringBuilder();
            foreach (var element in StringInfo.GetTextElementEnumerator(text.Normalize()).AsStrings())
            {
                font.Size = size;
                if (element.Contains('\n') || element.Contains('\r') || font.MeasureText(line.ToString() + element) > 515)
                {
                    Draw(line.ToString(), size);
                    line.Clear();
                    if (element.Contains('\n') || element.Contains('\r')) continue;
                }
                line.Append(element);
            }
            if (line.Length > 0) Draw(line.ToString(), size);
        }

        void Draw(string line, float size)
        {
            if (page is null || y + size > 790)
            {
                EndPage();
                page = document.BeginPage(595, 842);
                count++;
                y = 36;
            }
            font.Size = size;
            y += size + 5;
            page.DrawText(line, 40, y, SKTextAlign.Left, font, paint);
        }
    }

    private static IEnumerable<string> AsStrings(this TextElementEnumerator e)
    {
        while (e.MoveNext()) yield return e.GetTextElement();
    }

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
    private static string Number(decimal amount) => amount.ToString(CultureInfo.InvariantCulture);
}
