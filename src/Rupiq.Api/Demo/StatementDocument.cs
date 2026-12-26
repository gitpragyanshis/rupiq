using SkiaSharp;

internal static class StatementDocument
{
    public static byte[] Render(string statement)
    {
        using var stream = new MemoryStream();
        using var document = SKDocument.CreatePdf(stream);
        var canvas = document.BeginPage(850, 530);
        using var face = SKTypeface.FromFamilyName("monospace");
        using var font = new SKFont(face, 25);
        using var paint = new SKPaint { IsAntialias = true, Color = SKColor.Parse("#352988") };
        canvas.Clear(SKColors.White);
        canvas.DrawText("River Bank", 40, 65, SKTextAlign.Left, font, paint);
        font.Size = 15;
        canvas.DrawText("Account statement    /    INR    /    Synthetic demo data", 40, 98, SKTextAlign.Left, font, paint);
        var y = 158;
        int[] columns = [40, 178, 420, 546, 660];
        foreach (var line in statement.Split('\n'))
        {
            var cells = line.Split('|', StringSplitOptions.TrimEntries);
            for (var i = 0; i < cells.Length; i++)
            {
                canvas.DrawText(cells[i], columns[i], y, SKTextAlign.Left, font, paint);
            }
            paint.Color = SKColor.Parse("#e2dff4");
            canvas.DrawLine(40, y + 17, 810, y + 17, paint);
            paint.Color = SKColor.Parse("#24242d");
            y += 54;
        }
        document.EndPage();
        document.Close();
        return stream.ToArray();
    }
}
