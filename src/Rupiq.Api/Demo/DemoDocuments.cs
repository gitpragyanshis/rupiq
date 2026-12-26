using System.Globalization;
using Rupiq.Contracts.Bills;
using SkiaSharp;

internal static class DemoDocuments
{
    public static DemoDocument[] Create(DateOnly today)
    {
        var random = Random.Shared;
        DateOnly Day(int monthsAgo)
        {
            var month = today.AddMonths(-monthsAgo);
            int last = monthsAgo == 0 ? today.Day : DateTime.DaysInMonth(month.Year, month.Month);
            return new(month.Year, month.Month, random.Next(1, last + 1));
        }

        return [
            Render("Printed receipt", Day(2), "Mango Leaf Cafe", "Masala dosa", random.Next(80, 170), "Filter coffee", random.Next(25, 65)),
            Render("Utility bill", Day(1), "Blue River Power", "Electricity", random.Next(450, 1900), "Service fee", random.Next(45, 110)),
            Handwritten(Day(0), "Meera Kirana")
        ];
    }

    public static DemoDocument Handwritten(DateOnly date, string merchant) =>
        Render("Handwritten slip", date, merchant, "Rice", Random.Shared.Next(90, 420), "Milk", Random.Shared.Next(40, 90), true);

    private static DemoDocument Render(string title, DateOnly day, string merchant,
        string first, int price, string second, int fee, bool handwritten = false)
    {
        bool utility = title == "Utility bill";
        using var page = new SKBitmap(720, 820);
        using var canvas = new SKCanvas(page);
        canvas.Clear(SKColor.Parse(handwritten ? "#fffbed" : "#ffffff"));
        using var stream = handwritten ? typeof(DemoDocuments).Assembly.GetManifestResourceStream("Demo.Caveat.ttf") : null;
        using var face = stream is null ? SKTypeface.FromFamilyName(utility ? "sans-serif" : "monospace") : SKTypeface.FromStream(stream);
        using var font = new SKFont(face);
        using var ink = new SKPaint { IsAntialias = true, Color = SKColor.Parse(handwritten ? "#23468d" : "#192638") };
        using var rule = new SKPaint { Color = SKColor.Parse("#b6c8dc"), StrokeWidth = 2 };
        void Text(string value, float y, float size = 35, bool right = false)
        {
            font.Size = handwritten ? size * 1.27f : size;
            canvas.DrawText(value, right ? 665 : 55, y, right ? SKTextAlign.Right : SKTextAlign.Left, font, ink);
        }
        void Line(int y) => canvas.DrawLine(50, y, 670, y, rule);
        void Item(string name, int amount, int y, int size = 35)
        {
            Text(name, y, size);
            Text(amount.ToString("F2", CultureInfo.InvariantCulture), y, size, true);
        }
        if (handwritten)
        {
            for (int y = 115; y < 820; y += 72)
            {
                Line(y);
            }

            canvas.RotateDegrees(-1.5f, 360, 410);
        }
        if (utility)
        {
            using var band = new SKPaint { Color = SKColor.Parse("#def5f3") };
            canvas.DrawRect(0, 0, 720, 190, band);
        }
        Text(merchant, 96, 50);
        Text(utility ? "Electricity bill" : "Cash receipt", 168);
        Text($"#{Random.Shared.Next(100000, 1000000)}", 168, 30, true);
        Text("Date", 240);
        Text(day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 240, 35, true);
        if (!handwritten)
        {
            Line(275);
        }

        Text("Details", 312, 27);
        Text("INR", 312, 27, true);
        Item(first, price, 384);
        Item(second, fee, 456);
        Line(507);
        Item("Total INR", price + fee, 600, 44);
        Text("PAID", 672);
        Text("Sample document", 766, 24);
        using var image = page.Encode(SKEncodedImageFormat.Jpeg, 92);
        return new(title, day, handwritten, image.ToArray());
    }
}
