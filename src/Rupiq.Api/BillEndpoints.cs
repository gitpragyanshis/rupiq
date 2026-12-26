using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Contracts.Bills;
using Rupiq.Core;
using Rupiq.Core.Bills;
using Rupiq.Infrastructure.Data;
using Rupiq.Infrastructure.Storage;

internal static class BillEndpoints
{
    public static void MapBills(this WebApplication app)
    {
        var bills = app.MapGroup("/api/bills");
        // Blazor calls this server-to-server. Reject unsolicited browser form submissions.
        bills.AddEndpointFilter(async (context, next) =>
        {
            var request = context.HttpContext.Request;
            if (HttpMethods.IsPost(request.Method) && request.Headers["X-Rupiq-Client"] != "Blazor")
            {
                return Results.BadRequest();
            }

            return await next(context);
        });
        bills.MapPost("/", UploadAsync)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(BillUpload.MaxBytes + 65536));
        bills.MapPost("/{id:guid}/confirm", ConfirmAsync);
        bills.MapPost("/{id:guid}/actions/{action}", ChangeAsync);
        bills.MapGet("/", async (Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            var history = await db.Bills.AsNoTracking()
                .Where(b => b.UserId == ledger.Id && b.FileName != null && b.Stage != BillStage.Validating && b.Source != "Statement" && b.Stage != BillStage.Discarding)
                .OrderByDescending(b => b.CreatedAt).Take(50).ToArrayAsync(ct);
            return history.Select(b => View(b));
        });
        bills.MapGet("/{id:guid}", async (Guid id, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            var bill = await FindAsync(db, ledger, id, ct);
            return bill is null ? Results.NotFound() : Results.Ok(View(bill));
        });
        bills.MapGet("/{id:guid}/preview", async (Guid id, Ledger ledger, RupiqDbContext db,
            ReceiptStore store, CancellationToken ct) =>
        {
            var bill = await FindAsync(db, ledger, id, ct);
            if (bill?.ContentHash is null || bill.Stage is BillStage.Discarding or BillStage.Rejected)
            {
                return Results.NotFound();
            }

            var bytes = await store.ReadAsync(bill, ct);
            return Results.File(ReceiptPreview.Create(bytes).Jpeg, "image/jpeg");
        });
    }

    private static Task<Bill?> FindAsync(RupiqDbContext db, Ledger ledger, Guid id, CancellationToken ct) =>
        db.Bills.SingleOrDefaultAsync(b => b.Id == id && b.UserId == ledger.Id, ct);

    private static Receipt View(Bill b, bool duplicate = false) =>
        new(b.Id, b.FileName ?? "Receipt", b.Stage.ToString(), b.DocumentType, b.Handwritten,
            b.Merchant, b.BillDate, b.TotalMinor, b.Category, DisplayNotice(b), duplicate, ReceiptLine.Read(b.Metadata, b.TotalMinor));

    // Older failed scans stored provider-specific setup instructions.
    private static string? DisplayNotice(Bill bill) =>
        bill.Stage == BillStage.Failed && bill.Notice?.Contains("Sarvam", StringComparison.OrdinalIgnoreCase) == true
            ? "Rupiq AI couldn’t scan this receipt. Retry or enter the details manually."
            : bill.Notice;

    private static async Task<IResult> UploadAsync(HttpRequest request, Ledger ledger,
        RupiqDbContext db, ReceiptStore store, string language, bool handwritten, bool camera,
        CancellationToken ct)
    {
        var demo = request.Headers["X-Rupiq-Sample"] == "true";
        if (demo && !ledger.Sample)
        {
            return Results.NotFound();
        }

        if (!BillUpload.Languages.ContainsKey(language))
        {
            return Results.BadRequest("Unknown language.");
        }

        if (!request.HasFormContentType || request.ContentLength > BillUpload.MaxBytes + 65536)
        {
            return Results.BadRequest("Choose one file up to 10 MB.");
        }

        var form = await request.ReadFormAsync(ct);
        if (form.Files.Count != 1 || form.Files[0].Length is <= 0 or > BillUpload.MaxBytes)
        {
            return Results.BadRequest("Choose one file up to 10 MB.");
        }

        var file = form.Files[0];
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (name.Length is 0 or > 200 || name.Any(char.IsControl))
        {
            return Results.BadRequest("Choose a shorter file name.");
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        Task<Bill?> DuplicateAsync() => db.Bills.AsNoTracking()
            .SingleOrDefaultAsync(b => b.UserId == ledger.Id && b.ContentHash == hash, ct);
        if (await DuplicateAsync() is { } existing)
        {
            if (existing.Source == "Statement")
            {
                return Results.BadRequest("This statement is already in the inbox.");
            }
            return Results.Ok(View(existing, true));
        }

        string type;
        try
        {
            type = ReceiptPreview.Create(bytes).Type;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Results.BadRequest("Choose a readable JPG, PNG or unlocked PDF of up to five pages.");
        }
        var ext = type switch
        {
            "image/jpeg" => "jpg",
            "image/png" => "png",
            _ => "pdf"
        };
        var id = Guid.NewGuid();
        var bill = new Bill
        {
            Id = id,
            UserId = ledger.Id,
            FileName = name,
            ContentHash = hash,
            ContentType = type,
            FileSize = bytes.Length,
            Language = language,
            Handwritten = handwritten,
            Source = demo ? "Demo" : camera ? "Camera" : "Upload",
            BlobName = $"{ledger.Id}/{DateTime.UtcNow:yyyy/MM}/{id}/original.{ext}"
        };
        await store.PutAsync(bill, bytes, ct);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await ledger.PrepareWriteAsync(db, ct);
            db.Bills.Add(bill);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        {
            await store.DeleteAsync(bill, CancellationToken.None);
            if (await DuplicateAsync() is { } duplicate)
            {
                return Results.Ok(View(duplicate, true));
            }

            throw;
        }
        catch
        {
            if (!await db.Bills.AsNoTracking().AnyAsync(b => b.Id == id, CancellationToken.None))
            {
                await store.DeleteAsync(bill, CancellationToken.None);
            }

            throw;
        }
        return Results.Ok(View(bill));
    }

    private static async Task<IResult> ChangeAsync(Guid id, string action, Ledger ledger,
        RupiqDbContext db, CancellationToken ct)
    {
        var bill = await FindAsync(db, ledger, id, ct);
        if (bill is null)
        {
            return Results.NotFound();
        }

        switch (action, bill.Stage)
        {
            case ("extract", BillStage.NeedsClarification):
                bill.Stage = BillStage.ReadyToExtract;
                break;
            case ("retry", BillStage.Failed):
                bill.PollCount = 0;
                bill.Stage = bill.JobId is null ? BillStage.Uploaded : BillStage.Extracting;
                break;
            case ("manual", BillStage.Failed or BillStage.NeedsClarification):
                bill.Stage = BillStage.AwaitingConfirmation;
                break;
            case ("discard", BillStage.Failed or BillStage.AwaitingConfirmation or BillStage.NeedsClarification):
                bill.Stage = BillStage.Discarding;
                break;
            default:
                return Results.Conflict();
        }
        bill.Notice = null;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await ledger.PrepareWriteAsync(db, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Results.Conflict(); }
        await transaction.CommitAsync(ct);
        return Results.Ok(View(bill));
    }

    private static async Task<IResult> ConfirmAsync(Guid id, CreateExpense request, Ledger ledger,
        RupiqDbContext db, CancellationToken ct)
    {
        if (!request.IsValid(DateOnly.FromDateTime(DateTime.Today)))
        {
            return Results.BadRequest();
        }

        var bill = await FindAsync(db, ledger, id, ct);
        if (bill is null)
        {
            return Results.NotFound();
        }

        if (bill.Stage != BillStage.AwaitingConfirmation)
        {
            return Results.Conflict();
        }

        var category = await db.Categories.SingleOrDefaultAsync(c => c.Name == request.Category, ct);
        if (category is null)
        {
            return Results.BadRequest();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await ledger.PrepareWriteAsync(db, ct);
        var source = Reconciliation.Observe(ledger.Id, request, "Receipt");
        source.BillId = id;
        source.Metadata = ReceiptLine.Store(null, ReceiptLine.Read(bill.Metadata, request.AmountMinor), request.AmountMinor);
        if (bill.Metadata is { } metadata && metadata.ValueKind == System.Text.Json.JsonValueKind.Object &&
            metadata.TryGetProperty("reference", out var reference) && reference.ValueKind == System.Text.Json.JsonValueKind.String &&
            bill.TotalMinor == request.AmountMinor && bill.BillDate == request.SpentOn && bill.Merchant == request.Merchant.Trim())
        {
            source.Reference = reference.GetString();
        }
        var email = await db.InboxEmails.SingleOrDefaultAsync(m => m.UserId == ledger.Id && m.BillId == id, ct);
        source.EmailId = email?.Id;
        var (expense, matches) = await Reconciliation.Apply(db, source, request.MatchId, ct);
        if (expense is null)
        {
            return Results.Conflict(matches);
        }
        db.TransactionSources.Add(source);
        bill.Merchant = expense.Merchant;
        bill.BillDate = expense.SpentOn;
        bill.TotalMinor = expense.AmountMinor;
        bill.Category = expense.Category;
        bill.Stage = BillStage.Completed;
        bill.Notice = source.Linked ? "Linked to your existing expense. Your total is unchanged." : null;
        if (email is not null)
        {
            email.Status = "Extracted";
            email.Note = bill.Notice ?? "Receipt confirmed.";
        }
        // Stage is a concurrency token, so a second confirmation rolls back its expense.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Results.Conflict(); }
        await transaction.CommitAsync(ct);
        return Results.Ok(expense);
    }
}
