using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Rupiq.Contracts;
using Xunit;

public class SmartBuyTests
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void ConfigureTestLocation()
    {
        ShoppingLocation.Configure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["City"] = "Bengaluru",
            ["Alias"] = "Bangalore",
            ["PinCode"] = "560034"
        }).Build());
    }

    [Fact]
    public void LocationSwitchRequiresExactPinAndFulfillment()
    {
        var area = ShoppingLocation.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["City"] = "Pune",
            ["PinCode"] = "411001"
        }).Build());
        Assert.True(area.Scoped("Camera Pune 411001"));
        Assert.False(area.Scoped("Camera Pune"));
        Assert.False(area.Scoped("Camera Bengaluru 411001"));
        Assert.False(area.Scoped("Camera Pune 411001 560034"));
        Assert.True(DealFinder.Local("Delivery to Pune 411001", area));
        Assert.True(DealFinder.Local("In stock at PIN 411001", area));
        Assert.False(DealFinder.Local("Available in Pune", area));
        Assert.False(DealFinder.Local("Registered office Pune 411001", area));
        Assert.False(DealFinder.Local("Delivery to Pune 4110010", area));
        Assert.False(DealFinder.Local("Delivery to 560034", area));
        Assert.False(DealFinder.Local("No delivery to 411001", area));
        Assert.Throws<InvalidOperationException>(() => ShoppingLocation.Read(new ConfigurationBuilder().Build()));
    }

    [Fact]
    public void OldWishlistEvidenceCannotCrossLocations()
    {
        var wish = new Rupiq.Core.Wish
        {
            Product = Listing.Product,
            ProductKey = Listing.Product.ToUpperInvariant(),
            Listings = JsonSerializer.Serialize(new[] { Listing, Listing with { Area = ShoppingLocation.Current.Label }, Listing with { Area = "Bengaluru 560001", DeliveryEstimate = "Tomorrow" } })
        };
        Assert.Null(Wishlist.Describe(wish, [], false).Cost);
    }

    static readonly DateOnly Today = new(2026, 12, 26);
    const string Url = "https://www.amazon.in/dp/ABC1234567";
    static readonly DealFinder.Listing Listing = new("Apple AirPods 4", Url, 12900, BankOffer: "Bengaluru 10% off with HDFC");
    static readonly DealFinder.Evidence Source = new(Url, "Apple AirPods 4", ["Available in Bangalore 560034. Buy now ₹12,900.00. Bengaluru 10% off with HDFC"], null);

    [Theory]
    [InlineData("Samsung TV", "Samsung OLED TV S90D")]
    [InlineData("digital piano", "Yamaha Arius Digital Piano")]
    [InlineData("coffee", "Lavazza Coffee 250g")]
    public void DiscoveryIsSeparateFromPriceEvidence(string query, string model)
    {
        var merchant = Source with
        {
            Title = model,
            Highlights = ["₹12900"]
        };
        var names = DealFinder.GroundModels(query, [model, model + " Fake", query], [merchant]);
        Assert.Equal(model, Assert.Single(names));
        Assert.Empty(DealFinder.GroundModels(query, [model], [merchant with { Url = "https://example.org/product" }]));
        Assert.Empty(DealFinder.Validate([Listing with { Product = model }], [merchant], model, Today));
        Assert.DoesNotContain("₹", SmartBuy.DescribeModels(names));
        Assert.Contains("verified yet", SmartBuy.DescribeModels(names));
    }

    [Theory]
    [InlineData("Bangalore", true)]
    [InlineData("Bengaluru", true)]
    [InlineData("Mumbai", false)]
    [InlineData("", false)]
    public async Task DiscoveryUsesOnlyCityScopedSources(string city, bool expected)
    {
        object[] events =
        [
            new { type = "tool-input-available", toolCallId = "s", toolName = "web_search", input = new { query = $"Camera {city} 560034" } },
            new { type = "tool-output-available", toolCallId = "s", output = new { results = new[] { Source with { Title = "Buy Camera Z50 at Reliance Digital", Highlights = null } } } },
            new { type = "text-delta", delta = """{"models":["Camera Z99"]}""" },
            new { type = "finish", finishReason = "stop" }
        ];
        using var stream = new StringReader(string.Join("\n", events.Select(e => "data: " + JsonSerializer.Serialize(e))));
        string[] found = [];
        var listings = await DealFinder.Parse(stream, "Camera", Today, default, discovery: names => found = names);
        Assert.Empty(listings);
        Assert.Equal(expected ? new[] { "Camera Z50" } : Array.Empty<string>(), found);
    }

    [Fact]
    public void DiscoveryRequiresMerchantEvidenceEvenWithoutModelCodes()
    {
        var piano = Listing with
        {
            Product = "Yamaha Arius Digital Piano"
        };
        var source = Source with
        {
            Title = piano.Product
        };
        const string query = "digital piano available models";
        Assert.Single(DealFinder.Validate([piano], [source], query, Today));
        Assert.Empty(DealFinder.Validate([piano with { Product = "Yamaha Nova Digital Piano" }], [source], query, Today));
        Assert.Empty(DealFinder.Validate([piano with { Product = "Digital Piano" }], [source], query, Today));
    }

    [Fact]
    public void WasherDiscoveryPreservesTheBudgetAndSeparatesModels()
    {
        var first = ShoppingPrompt.Parse("Smart Buy: samsung washing machine new model under ₹30,000")!;
        first = first with
        {
            Plan = new("ask", "Which capacity?", ["7 kg", "8 kg"])
        };
        var search = ShoppingPrompt.Parse("Smart Buy: " + first.Resolve("8 kg"))!;
        Assert.False(search.NeedsDetails);
        Assert.True(search.Explore);
        var a = Listing with
        {
            Product = "Samsung 8kg Front Loading Washing Machine WW80TEST"
        };
        var b = a with
        {
            Product = a.Product.Replace("WW80TEST", "WW80NEXT"),
            Price = 13900,
            Url = Url + "2"
        };
        var evidence = new List<DealFinder.Evidence>
        {
            Source with { Title = a.Product },
            Source with { Title = b.Product, Url = b.Url, Highlights = ["Available in Bengaluru 560034. Buy now ₹13,900."] }
        };
        var results = DealFinder.Validate([a, b], evidence, search.Product, Today);
        Assert.Equal(2, results.Length);
        Assert.Empty(DealFinder.Validate([a, b], evidence, search.Product.Replace("8 kg", "9 kg"), Today));
        Assert.Empty(DealFinder.Validate([a, b], evidence, search.Product.Replace("8 kg", "8 kg top load"), Today));
        var choices = search with
        {
            Models = results.Select(x => x.Product).ToArray()
        };
        var exact = ShoppingPrompt.Parse("Smart Buy: " + choices.Resolve("1"))!;
        Assert.False(exact.Explore);
        Assert.Equal(" under ₹30,000", exact.Limit);
        Assert.Single(DealFinder.Validate([a, b], evidence, exact.Product, Today));
    }

    [Theory]
    [InlineData("Lumina 8", "Lumina 8 Outdoor")]
    [InlineData("Vento Q3", "Case compatible with Vento Q3")]
    [InlineData("Arc 33", "Arc 330")]
    public void ExactSearchRejectsUnrequestedVariantsAndAccessories(string product, string title)
    {
        var listing = Listing with
        {
            Product = product
        };
        Assert.Empty(DealFinder.Validate([listing], [Source with { Title = title }], product, Today));
        Assert.Single(DealFinder.Validate([listing], [Source with { Title = product }], product, Today));
    }

    [Fact]
    public void LatestFollowUpPreservesFeaturesAndNeedsIndependentEvidence()
    {
        var prompt = new ShoppingPrompt("Apple AirPods 4 with Active Noise Cancellation", " under ₹20,000");
        var query = prompt.Resolve("check the latest AirPods model then");
        Assert.Equal("Apple AirPods latest with Active Noise Cancellation under ₹20,000", query);
        var next = ShoppingPrompt.Parse("Smart Buy: " + query)!;
        Assert.Equal("Apple AirPods 4 with Active Noise Cancellation" + prompt.Limit, next.Resolve("4"));
        var listing = Listing with
        {
            Product = "Apple AirPods 4 with Active Noise Cancellation"
        };
        var hit = Source with
        {
            Title = "Apple AirPods 4 with Active Noise Cancellation"
        };
        string[] alternatives = [];
        Assert.Empty(DealFinder.Validate([listing], [hit], next.Product, Today, names => alternatives = names));
        Assert.Equal("Apple AirPods 4 with Active Noise Cancellation", Assert.Single(alternatives));
        var evidence = hit with
        {
            Highlights = ["Latest Apple AirPods 4 with Active Noise Cancellation. Available in Bengaluru 560034. Price ₹12,900."]
        };
        Assert.Single(DealFinder.Validate([listing], [evidence], next.Product, Today));
        Assert.Empty(DealFinder.Validate([Listing], [Source], next.Product, Today));
        Assert.Empty(DealFinder.Validate([listing], [evidence with { Published = DateTimeOffset.UnixEpoch }], next.Product, Today));
    }

    [Theory]
    [InlineData("AirPods 4")]
    [InlineData("AirPods4")]
    [InlineData("4")]
    public void FullModelReplyStaysInSmartBuy(string reply)
    {
        var family = ShoppingPrompt.Parse("Smart Buy: airpods under ₹13,000")!;
        var next = ShoppingPrompt.Parse("Smart Buy: " + family.Resolve(reply))!;
        Assert.Equal("airpods 4", next.Product);
        Assert.Equal(" under ₹13,000", next.Limit);
        Assert.Empty(next.Options);
        Assert.Null(family.Resolve("AirPods purchases last month"));
        Assert.Null(family.Resolve("How much did I spend?"));
    }

    [Fact]
    public void FullModelCanReplaceBudgetWithoutRepeatingBrand()
    {
        var prompt = ShoppingPrompt.Parse("Smart Buy: Apple iPhone under 50000")!;
        Assert.Equal("Apple iPhone 16 Pro under 70000", prompt.Resolve("iPhone16 Pro under 70000"));
        Assert.Equal("Apple iPhone 16 under 50000", prompt.Resolve("Apple iPhone 16"));
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("Yes, please!")]
    [InlineData("Yep.")]
    public void ConfirmationKeepsTheProductUntilAnEditionIsSelected(string reply)
    {
        var prompt = ShoppingPrompt.Parse("Smart Buy: AirPods 4 under ₹13,000")!;
        Assert.Null(prompt.Question);
        Assert.Null(prompt.Resolve(reply));
        var variants = prompt with
        {
            Plan = new("ask", "Which edition?", ["Studio", "Outdoor"])
        };
        Assert.Null(variants.Resolve(reply));
        Assert.Equal("AirPods 4 Studio available models under ₹13,000", variants.Resolve("Studio"));
        Assert.Null(variants.Resolve("Standard"));
    }

    [Fact]
    public void CompactModelClarificationPreservesBudgetAndSeparatesEditions()
    {
        var prompt = ShoppingPrompt.Parse("Smart Buy: AirPods4 under ₹13,000")!;
        Assert.False(prompt.NeedsDetails);
        Assert.Null(prompt.Resolve("standard"));
        Assert.Null(prompt.Resolve("ANC"));
        Assert.Null(prompt.Resolve("How much did I spend?"));
        Assert.Single(DealFinder.Validate([Listing], [Source], "AirPods4", Today));
        var anc = Source with
        {
            Title = "Apple AirPods4 ANC"
        };
        Assert.Empty(DealFinder.Validate([Listing], [anc], Listing.Product, Today));
        Assert.Single(DealFinder.Validate([Listing with { Product = "Apple AirPods 4 ANC" }], [anc], "AirPods 4 ANC", Today));
        Assert.Empty(DealFinder.Validate([Listing], [Source], "Apple AirPods 4 with Active Noise Cancellation", Today));
    }

    [Fact]
    public void BroadSearchAcceptsModelOrYearAndLeavesOtherQuestionsAlone()
    {
        var prompt = ShoppingPrompt.Parse("Smart Buy: iPhone under 75000")!;
        Assert.True(prompt.NeedsDetails);
        Assert.Equal("iPhone 16 Pro under 75000", prompt.Resolve("16 Pro"));
        Assert.Equal("iPhone 2024 under 75000", prompt.Resolve("2024"));
        Assert.Null(prompt.Resolve("My coupons"));
        Assert.False(ShoppingPrompt.Parse("Smart Buy: iPhone16 Pro")!.NeedsDetails);
    }

    [Fact]
    public void CouponRankUsesMerchantHistoryAndNeverStacks()
    {
        var owner = Guid.NewGuid();
        var (mail, coupon) = InboxExtractionTests.Offer(owner, CouponStore.Merchants[1], Today, 1);
        var (_, other) = InboxExtractionTests.Offer(owner, CouponStore.Merchants[0], Today, 0);
        Assert.Equal("Queued", mail.Status);
        Assert.Equal(coupon.EmailId, mail.Id);
        Assert.Contains(coupon.Code, mail.Body);
        ExpenseItem[] history = [new(Guid.NewGuid(), "Swiggy", "Dining", 80000, Today)];
        var cards = CouponStore.Rank([(other, ""), (coupon, mail.Body)], history, Today);
        Assert.Equal("Swiggy", cards[0].Merchant);
        Assert.Equal(12000, cards[0].EstimatedSaving);
        Assert.Equal(0, cards[0].Saving(29899));
        Assert.Equal(15000, cards[0].Saving(999999));
        Assert.Equal(0, (cards[0] with
        {
            Redeemed = true
        }).Saving(80000));
        Assert.Equal(0, (cards[0] with
        {
            Expired = true
        }).Saving(80000));
        var reply = SmartBuy.SearchCoupons([cards[0], cards[0] with { Code = "LESS", Percent = 5 }], "Coupons for Swiggy ₹800", true);
        Assert.Contains("₹680", reply);
        Assert.DoesNotContain("LESS", reply);
        Assert.DoesNotContain("BigBasket", reply);
    }

    [Fact]
    public void RejectsOldLaunchesFakePricesMismatchedVariantsAndUntrustedSources()
    {
        foreach (var url in new[] { "https://www.apple.com/in/newsroom/2024/09/airpods", "https://amazon.in.example.com/item", "http://amazon.in/item", "https://www.amazon.in/search/airpods" })
        {
            Assert.Empty(DealFinder.Validate([Listing with { Url = url }], [Source with { Url = url }], "AirPods 4", Today));
        }
        Assert.Empty(DealFinder.Validate([Listing], [Source with { Published = DateTimeOffset.Parse("2024-09-09T00:00:00Z") }], "AirPods 4", Today));
        Assert.Empty(DealFinder.Validate([Listing], [Source], "AirPods 4 Pro", Today));
        Assert.Empty(DealFinder.Validate([Listing with { Price = 1290 }], [Source], "AirPods 4", Today));
        Assert.Empty(DealFinder.Validate([Listing], [Source with { Highlights = ["In stock in Bangalore 560034. MRP ₹12,900, offer ₹11,900"] }], "AirPods 4", Today));
        Assert.Empty(DealFinder.Validate([Listing], [Source with { Highlights = ["Delivery to Bengaluru 560034 ₹12,900 · out of stock"] }], "AirPods 4", Today));
        Assert.Empty(DealFinder.Validate([Listing], [], "AirPods 4", Today));
        var verified = Assert.Single(DealFinder.Validate([Listing with { BankOffer = "Made up deal" }], [Source], "AirPods 4", Today));
        Assert.Null(verified.BankOffer);
        Assert.Null(verified.DeliveryTerms);
    }

    [Theory]
    [InlineData("Delivery to 560034 not possible", false)]
    [InlineData("Delivery to 560034 not currently available", false)]
    [InlineData("Delivery to Bangalore", false)]
    [InlineData("Delivery to Bangalore 560001", false)]
    [InlineData("Available across India", false)]
    [InlineData("Delivery in Mumbai", false)]
    [InlineData("Bangalore corporate office", false)]
    [InlineData("Not available in Bengaluru 560034", false)]
    [InlineData("Delivery to Bangalore 560034 unavailable", false)]
    [InlineData("Pickup in Bengaluru 560034", true)]
    [InlineData("Free delivery to Bangalore 560034", true)]
    [InlineData("Bengaluru 560034 store in stock", true)]
    public void RequiresLocalEvidence(string location, bool expected)
    {
        var hit = Source with
        {
            Highlights = [$"{location} · ₹12,900 · 10% off in Delhi"]
        };
        var results = DealFinder.Validate([Listing with { BankOffer = "10% off in Delhi" }], [hit], "AirPods 4", Today);
        Assert.Equal(expected, results.Length == 1);
        Assert.All(results, result => Assert.Null(result.BankOffer));
    }

    [Fact]
    public void CityIsSeparateFromVariantAndBudget()
    {
        Assert.Equal(("AirPods 4", (decimal?)560034), SmartBuy.ProductQuery("Smart Buy: AirPods 4 under 560034"));
        Assert.Equal(("AirPods 4", (decimal?)13000), SmartBuy.ProductQuery("Smart Buy: AirPods 4 in Bengaluru 560034 under ₹13,000"));
        Assert.Equal(("AirPods 4", (decimal?)13000), SmartBuy.ProductQuery("Smart Buy: AirPods 4 in Bengaluru under ₹13,000"));
        Assert.Equal(("AirPods 4", (decimal?)13000), SmartBuy.ProductQuery("Smart Buy: AirPods 4 under ₹13,000 in Bangalore"));
        var hit = Source with
        {
            Highlights = ["Delivery in Mumbai ₹12,900", "Delivery in Bangalore 560034 ₹13,900"]
        };
        Assert.Empty(DealFinder.Validate([Listing], [hit], "AirPods 4", Today));
        Assert.Contains("Bengaluru", SmartBuy.CompareOffers([], [], DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void ShoppingIntentDoesNotCaptureExpenseQueries()
    {
        Assert.True(SmartBuy.Handles("Smart Buy: coffee"));
        Assert.True(SmartBuy.Handles("My coupons"));
        Assert.True(SmartBuy.Handles("Where should I buy AirPods 4?"));
        Assert.False(SmartBuy.Handles("How much did I spend at Amazon?"));
    }

    [Fact]
    public void KeepsBudgetsLocalAndRanksIdenticalEvidenceConsistently()
    {
        var (product, budget) = SmartBuy.ProductQuery("Smart Buy: Apple AirPods 4 under ₹13,000");
        Assert.Equal("Apple AirPods 4", product);
        Assert.Equal(13000m, budget);
        const string second = "https://www.croma.com/apple-airpods-4/p/12345";
        var sources = new List<DealFinder.Evidence> { Source, Source with { Url = second } };
        var other = Listing with
        {
            Url = second
        };
        var first = DealFinder.Validate([Listing, other], sources, product, Today);
        var reversed = DealFinder.Validate([other, Listing], sources, product, Today);
        Assert.Equal(2, first.Length);
        Assert.Equal(first, reversed);
        var (_, coupon) = InboxExtractionTests.Offer(Guid.NewGuid(), CouponStore.Merchants.Single(m => m.Name == "Croma"), Today, 0);
        var cards = CouponStore.Rank([(coupon, "")], [], Today);
        var answer = SmartBuy.CompareOffers(DealCost.Rank(first), cards, DateTimeOffset.UnixEpoch);
        Assert.StartsWith("No complete total confirmed", answer);
        Assert.Contains("Simulation only", answer);
        Assert.Contains("📍 Bengaluru", answer);
        Assert.Equal(2, answer.Split("Bengaluru").Length);
        Assert.Contains("10% off with HDFC", answer);
        Assert.Null(ShoppingPrompt.Parse("Smart Buy: AirPods4")!.Question);
    }

    internal sealed class FakeBrowser : IMerchantBrowser
    {
        public Task<MerchantBrowser.Quote[]> Check(string[] urls, ShoppingLocation area, CancellationToken ct)
        {
            Assert.Equal(Url, Assert.Single(urls));
            Assert.Equal("560034", area.PinCode);
            return Task.FromResult<MerchantBrowser.Quote[]>([new(Url, Listing.Product, area.Label, "Delivery tomorrow", "₹12,900")]);
        }
    }

    [Theory]
    [InlineData("560034", "Delivery tomorrow", "₹12,900", true)]
    [InlineData("Deliver to\nBengaluru 560034\u200c", "FREE delivery Wednesday, 30 December. Details", "₹12,900", true)]
    [InlineData("560001", "Delivery tomorrow", "₹12,900", false)]
    [InlineData("560034", "Delivery not available", "₹12,900", false)]
    [InlineData("560034", "Delivery tomorrow", "MRP ₹12,900", false)]
    [InlineData("560034", "Delivery tomorrow", "₹12,900 on exchange", false)]
    [InlineData("560034", "Delivery tomorrow", "₹12,900 ₹11,900", false)]
    [InlineData("560034", "Select location", "₹12,900", false)]
    public void RequiresBoundMerchantQuote(string pin, string delivery, string price, bool accepted)
    {
        var page = new MerchantBrowser.Quote(Url, Listing.Product, pin, delivery, price);
        var result = DealFinder.VerifyPage(page, Listing.Product);
        Assert.Equal(accepted, result != null);
        Assert.Null(DealFinder.VerifyPage(page with
        {
            Title = "AirPods 4 Pro"
        }, Listing.Product));
    }

    [Theory]
    [InlineData("Only 2 left in stock.", true)]
    [InlineData("In stock", true)]
    [InlineData("Only 0 left in stock.", false)]
    [InlineData("Currently unavailable.", false)]
    [InlineData("Not in stock", false)]
    public void MerchantStockMustBeAffirmative(string status, bool expected)
    {
        Assert.Equal(expected, MerchantBrowser.InStock(status));
    }

    [Fact]
    public void DeliveryDateIsSeparateFromFeesAndBoundToSelectedVariant()
    {
        var page = new MerchantBrowser.Quote(Url, "Camera Q7 (Blue, 128 GB)", "Deliver to Bengaluru 560034",
            "FREE delivery Wednesday, 30 December. Details", "₹12,900");
        var quote = Assert.IsType<DealFinder.Listing>(DealFinder.VerifyPage(page, "Camera Q7"));
        Assert.Equal(page.Title, quote.Product);
        Assert.Equal("Wednesday, 30 December", quote.DeliveryEstimate);
        Assert.Equal(0m, Assert.Single(DealCost.Rank([quote])).Delivery);
        Assert.Null(DealFinder.VerifyPage(page, "Camera Q7 (Red, 128 GB)"));
        Assert.Null(DealFinder.VerifyPage(page with
        {
            Delivery = "Cannot ship. Delivery tomorrow"
        }, "Camera Q7"));
        var conditional = DealFinder.VerifyPage(page with
        {
            Delivery = "Free delivery tomorrow only for members"
        }, "Camera Q7");
        Assert.Null(conditional?.DeliveryTerms);
    }

    [Theory]
    [InlineData("https://www.amazon.in@localhost/dp/ABC1234567")]
    [InlineData("https://www.amazon.in/checkout")]
    [InlineData("https://www.flipkart.com/redirect")]
    [InlineData("https://www.croma.com/login")]
    public void BrowserRejectsNonProductLinks(string link)
    {
        Assert.Null(MerchantBrowser.ProductUrl(link));
    }

    [Fact]
    public async Task ScopedSearchAndPriceAloneCannotCreateListing()
    {
        object[] events =
        [
            new { type = "tool-input-available", toolCallId = "a", toolName = "web_search", input = new { query = "AirPods 4 Bengaluru 560034" } },
            new { type = "tool-output-available", toolCallId = "a", output = new { results = new[] { Source } } },
            new { type = "text-delta", delta = JsonSerializer.Serialize(new { listings = new[] { Listing } }) },
            new { type = "finish", finishReason = "stop" }
        ];
        using var reader = new StringReader(string.Join("\n", events.Select(e => "data: " + JsonSerializer.Serialize(e))));
        Assert.Empty(await DealFinder.Parse(reader, Listing.Product, Today, default));
    }

    [Fact]
    public void ConflictingMerchantHitsBlockEvenAnAgentProposedPrice()
    {
        var other = Source with
        {
            Highlights = ["Available in Bangalore 560034. Price ₹11,900"]
        };
        Assert.Empty(DealFinder.Validate([Listing], [Source, other], Listing.Product, Today));
    }

    [Fact]
    public async Task NoEvidenceMeansNoRecommendation()
    {
        var json = JsonSerializer.Serialize(new
        {
            listings = new[] { Listing }
        });
        using var reader = new StringReader("data: " + JsonSerializer.Serialize(new
        {
            type = "text-delta",
            delta = json
        }) +
            "\n\ndata: " + JsonSerializer.Serialize(new
            {
                type = "finish",
                finishReason = "stop"
            }));
        Assert.Empty(await DealFinder.Parse(reader, "AirPods 4", Today, default));
    }

    [Fact]
    public void WaiverCanBeatLowerStickerPriceWithoutCountingCardOffers()
    {
        var amazon = new DealFinder.Listing("AC", Url, 32999, "Free delivery to Bengaluru 560034", "Installation fee ₹1,499",
            "Coupon SAVE500 for extra ₹500 off for everyone", "HDFC credit card ₹5000 off");
        var croma = new DealFinder.Listing("AC", "https://www.croma.com/product/ac", 34000,
            "Delivery included", "Standard installation waived", "Use code DEAL500 for additional ₹500 off for all users");
        var unknown = new DealFinder.Listing("AC", "https://www.flipkart.com/product/ac", 30000);
        var costs = DealCost.Rank([amazon, unknown, croma]);
        Assert.Equal(croma, costs[0].Item);
        Assert.Equal(33500, costs[0].KnownCost);
        Assert.Equal(33998, costs[1].KnownCost);
        Assert.False(costs[2].Complete);
        Assert.Equal(costs, DealCost.Rank([croma, amazon, unknown]));
        Assert.Equal(2, DealCost.Rank([amazon, unknown, croma], 33500).Length);
        var answer = SmartBuy.CompareOffers(costs, [], DateTimeOffset.UnixEpoch);
        Assert.StartsWith("Lowest confirmed total · Croma ₹33500", answer);
        Assert.Contains("Installation waived", answer);
        Assert.Contains("Known costs ₹30000 + unknown fees", answer);
        Assert.Contains("Amazon · Bank · HDFC credit card ₹5000 off", answer.Split("Conditional offers and terms")[1]);
    }

    [Theory]
    [InlineData("₹99 shipping", "Installation: ₹1,250.50", "Coupon EXTRA: extra 10% off up to ₹250 for everyone", 250, 13999.50)]
    [InlineData("Free shipping", "No installation required", "Code SAVE for extra 10% off on orders of ₹12,900+ for everyone", 1290, 11610)]
    [InlineData("Delivery ₹100", "Installation included", "Code SAVE for extra 10% off on orders above ₹12,900 for everyone", 0, 13000)]
    [InlineData("Delivery ₹100", "Installation included", "Code SAVE for extra ₹200 off for everyone with HDFC card", 0, 13000)]
    [InlineData("Delivery ₹100", "Installation included", "Code SAVE for extra ₹200 off for new customers", 0, 13000)]
    public void CalculatesOnlyExplicitChargesAndApplicableUniversalDiscounts(string delivery, string installation, string coupon, int discount, double total)
    {
        var cost = DealCost.Calculate(Listing with
        {
            DeliveryTerms = delivery,
            InstallationTerms = installation,
            Coupon = coupon
        });
        Assert.True(cost.Complete);
        Assert.Equal(discount, cost.Discount);
        Assert.Equal((decimal)total, cost.KnownCost);
    }

    [Fact]
    public void RejectsShortenedQuotesAndKeepsConditionsOutOfTotals()
    {
        var source = Source with
        {
            Highlights = ["Available in Bengaluru 560034. Buy now ₹12,900. Free delivery with membership. Installation waived on exchange. Coupon SAVE for extra ₹500 off for everyone using select cards. HDFC Bank 10% off on EMI."]
        };
        var listing = Listing with
        {
            DeliveryTerms = "Free delivery",
            InstallationTerms = "Installation waived on exchange",
            Coupon = "Coupon SAVE for extra ₹500 off for everyone",
            BankOffer = "HDFC Bank 10% off on EMI"
        };
        var result = Assert.Single(DealFinder.Validate([listing], [source], "AirPods 4", Today));
        Assert.Null(result.Coupon);
        Assert.Null(result.DeliveryTerms);
        Assert.Equal(listing.BankOffer, result.BankOffer);
        var cost = DealCost.Calculate(result);
        Assert.Null(cost.Installation);
        Assert.Equal(12900, cost.KnownCost);
        Assert.Contains("Installation waived on exchange", SmartBuy.CompareOffers([cost], [], DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void FeesCannotEstablishPriceAndAdjacentRestrictionsInvalidateWaivers()
    {
        var hit = Source with
        {
            Highlights = ["Available in Bengaluru 560034. Price ₹12,900. Installation fee Rs. 499. Free delivery. Only for members."]
        };
        Assert.Empty(DealFinder.Validate([Listing with { Price = 499 }], [hit], "AirPods 4", Today));
        var item = Listing with
        {
            InstallationTerms = "Installation fee Rs. 499",
            DeliveryTerms = "Free delivery"
        };
        var cost = DealCost.Calculate(Assert.Single(DealFinder.Validate([item], [hit], "AirPods 4", Today)));
        Assert.Null(cost.Delivery);
        Assert.Equal(499m, cost.Installation);
    }

    [Fact]
    public void WishlistMatchesOtherStoresWithoutStackingOrChangingTheVerifiedTotal()
    {
        var wish = new Rupiq.Core.Wish
        {
            Product = "AirPods 4",
            ProductKey = "AIRPODS 4",
            TargetMinor = 1100000,
            Listings = JsonSerializer.Serialize(new[] {
                Listing with { Area = ShoppingLocation.Current.Label, DeliveryEstimate = "Tomorrow", DeliveryTerms = "Free delivery", InstallationTerms = "No installation required" },
                Listing with { Area = ShoppingLocation.Current.Label, DeliveryEstimate = "Tomorrow", Url = "https://www.croma.com/apple-airpods-4/p/12345", Price = 13500,
                    DeliveryTerms = "Delivery ₹100", InstallationTerms = "No installation required",
                    Coupon = "Code SAVE for extra ₹500 off for everyone" } })
        };
        var (_, coupon) = InboxExtractionTests.Offer(Guid.NewGuid(), CouponStore.Merchants.Single(m => m.Name == "Croma"), Today, 9, matching: true);
        var card = Assert.Single(CouponStore.Rank([(coupon, "")], [], Today));
        var result = Wishlist.Describe(wish, [card], true);
        Assert.Equal("Amazon", result.Merchant);
        Assert.Equal(12900m, result.Cost);
        Assert.Equal("Croma", result.Match!.Merchant);
        Assert.Equal(12100m, result.Match.EstimatedCost);
        Assert.Null(Wishlist.Describe(wish, [card with { Redeemed = true }, card with { Expired = true },
            card with { MinimumMinor = 1350001 }, card with { Merchant = "Apple" }], true).Match);
    }

    internal sealed class FakeCowork(string model, string date = "2026-12-26") : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("chat.sarvamclaw.sarvam.ai", request.RequestUri!.Host);
            Assert.Equal("Bearer test", request.Headers.Authorization?.ToString());
            Assert.False(request.Headers.Contains("X-Panja-Origin"));
            if (request.Method == HttpMethod.Get)
            {
                Assert.Equal("/v1/agents/owned/settings", request.RequestUri.AbsolutePath);
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        settings = new
                        {
                            model,
                            builtin_tools = new
                            {
                                web_search = true
                            }
                        }
                    })
                };
            }
            var json = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("owned", json.GetProperty("agentId").GetString());
            if (request.RequestUri.AbsolutePath == "/v1/conversations")
            {
                return new(HttpStatusCode.Created)
                {
                    Content = JsonContent.Create(new
                    {
                        id = "session"
                    })
                };
            }
            Assert.Equal("/v1/responses", request.RequestUri.AbsolutePath);
            var part = json.GetProperty("message").GetProperty("parts")[0];
            Assert.Equal("text", part.GetProperty("type").GetString());
            Assert.Contains("AirPods 4", part.GetProperty("text").GetString());
            Assert.Contains("Never report prices or offers", part.GetProperty("text").GetString());
            Assert.Contains("Delivery PIN 560034", part.GetProperty("text").GetString());
            Assert.Contains("site:domain", part.GetProperty("text").GetString());
            Assert.Contains("ONLY in Bengaluru (Bangalore)", part.GetProperty("text").GetString());
            Assert.Contains(date, part.GetProperty("text").GetString());
            Assert.False(json.TryGetProperty("history", out _));
            object[] events =
            [
                new { type = "tool-input-available", toolCallId = "search", toolName = "web_search", input = new { query = "AirPods 4 Bengaluru 560034" } },
                new { type = "tool-output-available", toolCallId = "search", output = new { results = new[] { Source } } },
                new { type = "start-step" },
                new { type = "text-delta", delta = JsonSerializer.Serialize(new { listings = new[] { Listing } }) },
                new { type = "finish", finishReason = "stop" }
            ];
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(string.Join("\n\n", events.Select(e => "data: " + JsonSerializer.Serialize(e))))
            };
        }
    }

    [Fact]
    public async Task VerifiedSearchCacheIsPrivateAndManualRefreshBypassesIt()
    {
        var handler = new FakeCowork("sarvam-105b");
        using var client = new HttpClient(handler) { BaseAddress = new("https://chat.sarvamclaw.sarvam.ai/") };
        client.DefaultRequestHeaders.Authorization = new("Bearer", "test");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sarvam:DealFinderAgentId"] = "owned" }).Build();
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var finder = new DealFinder(client, config, cache, new FakeBrowser());
        var owner = Guid.NewGuid();
        var first = await finder.Lookup(owner, "AirPods 4", Today, default, _ => { });
        Assert.Single(first.Listings);
        var repeat = await finder.Lookup(owner, "AirPods 4", Today, default, _ => { });
        Assert.True(repeat.Cached);
        Assert.Equal(first.CheckedAt, repeat.CheckedAt);
        Assert.Equal(3, handler.Calls);
        Assert.False((await finder.Lookup(Guid.NewGuid(), "AirPods 4", Today, default, _ => { })).Cached);
        Assert.False((await finder.Lookup(owner, "AirPods 4", Today, default, _ => { }, refresh: true)).Cached);
        Assert.Equal(9, handler.Calls);
    }

    [Theory]
    [InlineData("sarvam-105b", true)]
    [InlineData("unknown", false)]
    public async Task CoworkChecksPrimaryModelAndRequiresSearchEvidence(string model, bool enabled)
    {
        var handler = new FakeCowork(model);
        using var client = new HttpClient(handler) { BaseAddress = new("https://chat.sarvamclaw.sarvam.ai/") };
        client.DefaultRequestHeaders.Authorization = new("Bearer", "test");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sarvam:DealFinderAgentId"] = "owned" }).Build();
        var finder = new DealFinder(client, config, browser: new FakeBrowser());
        if (enabled)
        {
            var listing = Assert.Single(await finder.Find("AirPods 4", Today, default));
            Assert.Equal(Listing.Price, listing.Price);
            Assert.Null(listing.BankOffer);
            Assert.Equal(3, handler.Calls);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => finder.Find("AirPods 4", Today, default));
            Assert.Equal(1, handler.Calls);
        }
    }
}
