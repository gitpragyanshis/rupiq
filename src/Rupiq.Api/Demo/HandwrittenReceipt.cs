using System.Globalization;
using SkiaSharp;

internal static class HandwrittenReceipt
{
    public static byte[] Render(DateOnly day, string merchant)
    {
        using var page = new SKBitmap(720, 820);
        using var canvas = new SKCanvas(page);
        canvas.Clear(SKColor.Parse("#fffbed"));
        using var stream = typeof(HandwrittenReceipt).Assembly.GetManifestResourceStream("Demo.Caveat.ttf")
            ?? throw new InvalidOperationException("The handwriting font is missing.");
        using var face = SKTypeface.FromStream(stream);
        using var font = new SKFont(face);
        using var ink = new SKPaint { IsAntialias = true, Color = SKColor.Parse("#23468d") };
        using var rule = new SKPaint { Color = SKColor.Parse("#b6c8dc"), StrokeWidth = 2 };
        void Text(string value, float y, float size = 35, bool right = false)
        {
            font.Size = size * 1.27f;
            canvas.DrawText(value, right ? 665 : 55, y, right ? SKTextAlign.Right : SKTextAlign.Left, font, ink);
        }
        void Item(string name, int amount, int y, int size = 35)
        {
            Text(name, y, size);
            Text(amount.ToString("F2", CultureInfo.InvariantCulture), y, size, true);
        }
        for (int y = 115; y < 820; y += 72)
        {
            canvas.DrawLine(50, y, 670, y, rule);
        }
        canvas.RotateDegrees(-1.5f, 360, 410);
        Text(merchant, 96, 50);
        Text("Cash receipt", 168);
        Text($"#{Random.Shared.Next(100000, 1000000)}", 168, 30, true);
        Text("Date", 240);
        Text(day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 240, 35, true);
        Text("Details", 312, 27);
        Text("INR", 312, 27, true);
        var rice = Random.Shared.Next(90, 420);
        var milk = Random.Shared.Next(40, 90);
        Item("Rice", rice, 384);
        Item("Milk", milk, 456);
        canvas.DrawLine(50, 507, 670, 507, rule);
        Item("Total INR", rice + milk, 600, 44);
        Text("PAID", 672);
        Text("Sample document", 766, 24);
        using var image = page.Encode(SKEncodedImageFormat.Jpeg, 92);
        return image.ToArray();
    }
}
