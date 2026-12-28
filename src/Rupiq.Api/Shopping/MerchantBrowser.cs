using Microsoft.Playwright;
using System.Diagnostics;
using System.Text.RegularExpressions;

internal interface IMerchantBrowser
{
    Task<MerchantBrowser.Quote[]> Check(string[] urls, ShoppingLocation area, CancellationToken ct);
}

// Cowork supplies candidate links only. No prompts, scripts, cookies or selectors come from the agent.
internal sealed class MerchantBrowser : IMerchantBrowser
{
    internal sealed record Quote(string Url, string Title, string Destination, string Delivery, string Price);
    private static readonly SemaphoreSlim Capacity = new(2);

    internal static bool InStock(string status) =>
        Regex.IsMatch(status.Trim(), @"(?i)^(?:only [1-9][0-9]* left )?in stock\.?$");

    internal static string? ProductUrl(string? link)
    {
        if (link is not { Length: <= 600 } || DealFinder.Merchant(link) == null)
        {
            return null;
        }
        var uri = new Uri(link);
        var path = uri.AbsolutePath.TrimEnd('/');
        var valid = uri.IdnHost switch
        {
            "www.amazon.in" => Regex.IsMatch(path, @"^/(?:[A-Za-z0-9_-]+/)?dp/[A-Z0-9]{10}$"),
            "www.flipkart.com" => Regex.IsMatch(path, @"^/[a-z0-9-]+/p/itm[a-z0-9]+$"),
            "www.croma.com" => Regex.IsMatch(path, @"^/[a-z0-9-]+/p/[0-9]+$"),
            _ => false
        };
        return valid ? $"https://{uri.IdnHost}{path}" : null;
    }

    public async Task<Quote[]> Check(string[] urls, ShoppingLocation area, CancellationToken ct)
    {
        if (urls.Length == 0 || !await Capacity.WaitAsync(TimeSpan.FromSeconds(2), ct))
        {
            return [];
        }
        try
        {
            using var engine = await Playwright.CreateAsync();
            await using var browser = await engine.Chromium.LaunchAsync(new()
            {
                Channel = "chrome",
                Headless = true,
                ChromiumSandbox = true,
                Timeout = 10000
            });
            var results = await Task.WhenAll(urls.Select(url => Visit(browser, url, area))).WaitAsync(ct);
            return results.OfType<Quote>().ToArray();
        }
        catch (PlaywrightException)
        {
            Activity.Current?.SetTag("rupiq.search.browser.launch_failed", true);
            return [];
        }
        finally
        {
            Capacity.Release();
        }
    }

    private static async Task<Quote?> Visit(IBrowser browser, string url, ShoppingLocation area)
    {
        var host = new Uri(url).IdnHost;
        var stage = "open";
        try
        {
            await using var context = await browser.NewContextAsync(new()
            {
                AcceptDownloads = false,
                ServiceWorkers = ServiceWorkerPolicy.Block,
                Locale = "en-IN"
            });
            var page = await context.NewPageAsync();
            page.SetDefaultTimeout(6000);
            await context.RouteAsync("**/*", async route =>
            {
                var req = route.Request;
                var target = new Uri(req.Url);
                var domain = host[4..];
                var allowed = target.IdnHost == domain || target.IdnHost.EndsWith("." + domain, StringComparison.Ordinal)
                    || (domain == "flipkart.com" && target.IdnHost.EndsWith(".flixcart.com", StringComparison.Ordinal))
                    || (domain == "amazon.in" && target.IdnHost.EndsWith(".media-amazon.com", StringComparison.Ordinal));
                if (!allowed || target.Scheme != "https" || !target.IsDefaultPort || req.ResourceType is "media" or "font" ||
                    (req.IsNavigationRequest && (req.Frame != page.MainFrame || ProductUrl(req.Url) != url)))
                {
                    await route.AbortAsync();
                    return;
                }
                await route.ContinueAsync();
            });
            var response = await page.GotoAsync(url, new()
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 15000
            });
            if (response?.Ok != true || ProductUrl(page.Url) != url)
            {
                stage = "blocked_or_redirected";
                return null;
            }
            var pin = area.PinCode;
            stage = "location_control";
            if (host == "www.amazon.in")
            {
                await page.Locator("#nav-global-location-popover-link").ClickAsync();
                await page.Locator("#GLUXZipUpdateInput").PressSequentiallyAsync(pin, new()
                {
                    Delay = 85
                });
                stage = "pin_entered";
                var reload = await page.RunAndWaitForResponseAsync(
                    () => page.Locator("#GLUXZipUpdate input").First.ClickAsync(),
                    r => r.Request.IsNavigationRequest && r.Request.Frame == page.MainFrame && ProductUrl(r.Url) == url,
                    new()
                    {
                        Timeout = 16000
                    });
                if (!reload.Ok)
                {
                    return null;
                }
                stage = "pin_submitted";
                await page.Locator("#glow-ingress-block").Filter(new()
                {
                    HasText = pin
                }).WaitForAsync();
                stage = "pin_confirmed";
                var stock = await page.Locator("#availability:visible").First.InnerTextAsync();
                if (!InStock(stock))
                {
                    stage = "stock_unconfirmed";
                    return null;
                }
                stage = "stock_confirmed";
                var primary = page.Locator("#mir-layout-DELIVERY_BLOCK-slot-PRIMARY_DELIVERY_MESSAGE_LARGE:visible");
                var delivery = await (await primary.CountAsync() == 1 ? primary : page.Locator("#deliveryBlockMessage:visible")).InnerTextAsync();
                var price = await page.Locator("#corePriceDisplay_desktop_feature_div .priceToPay:visible").InnerTextAsync();
                if (ProductUrl(page.Url) != url)
                {
                    return null;
                }
                stage = "read";
                return new(url, await page.Locator("#productTitle").InnerTextAsync(),
                    await page.Locator("#glow-ingress-block").InnerTextAsync(), delivery, price);
            }

            if (host == "www.flipkart.com")
            {
                await page.WaitForLoadStateAsync(LoadState.Load, new()
                {
                    Timeout = 12000
                });
                await page.GetByText("Select delivery location", new()
                {
                    Exact = true
                }).First.ClickAsync();
                stage = "location_opened";
                await page.Locator("input[placeholder*='pin' i]:visible").FillAsync(pin);
                stage = "pin_entered";
                // Only a PIN-wide suggestion is eligible. Never select a street or confirm a map position.
                await page.GetByText(new Regex($@"^[\p{{L}} .-]+\s+{pin}\s+India$")).ClickAsync();
            }
            else
            {
                await page.GetByText(new Regex("(?i)^(change|enter pin ?code)$")).First.ClickAsync();
                await page.Locator("input[placeholder*='pin' i]:visible").FillAsync(pin);
                await page.GetByRole(AriaRole.Button, new()
                {
                    NameRegex = new("(?i)^(check|apply)$")
                }).ClickAsync();
            }
            stage = "pin_submitted";
            await page.WaitForFunctionAsync("""
                pin => /place pin on the exact location/i.test(document.body.innerText) ||
                    (document.body.innerText.split(/delivery details|delivery options/i)[1] || '').slice(0,180).includes(pin)
                """, pin, new()
            {
                Timeout = 10000
            });
            if (await page.GetByText(new Regex("(?i)place pin on the exact location")).First.IsVisibleAsync())
            {
                stage = "map_required";
                return null;
            }
            stage = "delivery";
            // Require one in-stock product offer and agreement with the visible main price.
            var quote = await page.EvaluateAsync<Quote?>("""
                url => {
                    const products = [...document.querySelectorAll('script[type="application/ld+json"]')]
                        .flatMap(s => JSON.parse(s.textContent)).filter(p => p?.['@type'] === 'Product');
                    if (products.length !== 1) return null;
                    const {name, offers} = products[0];
                    if (!name || offers?.priceCurrency !== 'INR' || !offers.availability?.endsWith('/InStock')) return null;
                    const body = document.body.innerText;
                    const section = body.split(/delivery details|delivery options/i)[1]?.split(/seller:|see other sellers|specifications/i)[0];
                    const title = document.querySelector('h1')?.innerText?.split('...')[0].trim();
                    if (!title || !name.toLowerCase().startsWith(title.toLowerCase()) || !section || section.length > 600) return null;
                    const price = body.slice(body.indexOf(title) + title.length).match(/^₹[0-9,.]+$/m)?.[0];
                    if (!price || Number(price.slice(1).replaceAll(',', '')) !== Number(offers.price)) return null;
                    return {Url:url, Title:name, Destination:section, Delivery:section, Price:price};
                }
                """, url);
            if (quote != null && ProductUrl(page.Url) == url)
            {
                stage = "read";
                return quote;
            }
            return null;
        }
        catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
        {
            return null;
        }
        finally
        {
            Activity.Current?.SetTag("rupiq.search.browser." + host, stage);
        }
    }
}
