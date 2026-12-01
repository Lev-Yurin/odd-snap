using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace OddSnap.Services;

/// <summary>Attaches only the user-selected screenshot to the Google AI Mode composer.
/// Uses a dedicated, visible Chrome/Edge profile and never accesses the system clipboard.</summary>
internal static class GoogleAiBrowserHandoff
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static IPlaywright? _playwright;
    private static IBrowserContext? _context;

    private static readonly Regex UploadNames = new(
        @"^(upload|attach|add|choose|select)( an?| the)? (images?|photos?|files?|attachments?)(\b.*)?$|^(загрузить|прикрепить|добавить|выбрать) (изображени[ея]|фото|файл[ы]?)(\b.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex MenuNames = new(
        @"^(image menu|add images? and files?|add files and more|add attachments?|add more|add|plus|\+|image|files?|меню изображений|добавить|вложения|файлы)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static void Start(Bitmap image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, ImageFormat.Png);
        var bytes = stream.ToArray();
        if (bytes.Length > 20 * 1024 * 1024)
            throw new InvalidOperationException("The selected image is larger than 20 MB. Select a smaller area.");
        _ = Task.Run(() => AttachAsync(bytes));
    }

    private static async Task AttachAsync(byte[] png)
    {
        await Gate.WaitAsync();
        try
        {
            var context = await GetContextAsync();
            var initial = context.Pages.FirstOrDefault(p => !p.IsClosed && p.Url == "about:blank");
            var page = initial ?? await context.NewPageAsync();
            await page.BringToFrontAsync();
            try
            {
                await page.GotoAsync("https://www.google.com/ai?hl=en",
                    new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 25000 });
            }
            catch (PlaywrightException)
            {
                if (page.IsClosed) throw;
            }

            if (!await TryAttachToComposerAsync(page, png, TimeSpan.FromSeconds(35)))
                throw new InvalidOperationException("Google AI Mode did not expose an image upload control. Sign in if required, check availability, or attach the image manually.");
        }
        catch (Exception ex)
        {
            AppDiagnostics.LogWarning("capture.google-ai", ex.Message, ex);
            await OfferManualSaveAsync(png, ex.Message);
        }
        finally { Gate.Release(); }
    }

    internal static async Task<bool> TryAttachToComposerAsync(IPage page, byte[] png, TimeSpan timeout)
    {
        var payload = new FilePayload { Name = "screenshot.png", MimeType = "image/png", Buffer = png };
        var end = DateTime.UtcNow + timeout;
        page.SetDefaultTimeout(5000);
        bool menuOpened = false;
        while (!page.IsClosed && DateTime.UtcNow < end)
        {
            if (!IsGoogleAiPage(page.Url))
            {
                // Sign-in, consent and unsupported-region pages are left to the user.
                // Never attach an image to a different origin.
                await Task.Delay(500);
                continue;
            }

            var input = await FindImageInputAsync(page);
            if (input is not null)
            {
                if (!IsGoogleAiPage(page.Url)) return false;
                await input.SetInputFilesAsync(payload, new() { Timeout = 5000 });
                return true;
            }

            var upload = await FindVisibleControlAsync(page, UploadNames);
            if (upload is not null)
            {
                if (await TryFileChooserAsync(page, upload, payload)) return true;
            }
            else if (!menuOpened)
            {
                var menu = await FindVisibleControlAsync(page, MenuNames);
                if (menu is not null)
                {
                    if (await TryFileChooserAsync(page, menu, payload)) return true;
                    menuOpened = true;
                }
            }
            await Task.Delay(350);
        }
        return false;
    }

    private static async Task<IBrowserContext> GetContextAsync()
    {
        if (_context is not null && _context.Pages.Any(p => !p.IsClosed)) return _context;
        if (_context is not null)
        {
            try { await _context.CloseAsync(); } catch (PlaywrightException) { }
            _context = null;
        }
        _playwright ??= await Playwright.CreateAsync();
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OddSnap-Fork", "GoogleAI");
        Directory.CreateDirectory(root);
        PlaywrightException? failure = null;
        foreach (var channel in new[] { "chrome", "msedge" })
        {
            try
            {
                _context = await _playwright.Chromium.LaunchPersistentContextAsync(
                    Path.Combine(root, channel), new()
                    {
                        Channel = channel,
                        Headless = false,
                        Locale = "en-US",
                        Timeout = 20000,
                        ViewportSize = ViewportSize.NoViewport
                    });
                return _context;
            }
            catch (PlaywrightException ex) { failure = ex; }
        }
        throw new InvalidOperationException("Google AI Mode needs an installed Chrome or Microsoft Edge browser.", failure);
    }

    internal static bool IsGoogleAiPage(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https") return false;
        if (!uri.Host.Equals("www.google.com", StringComparison.OrdinalIgnoreCase) &&
            !uri.Host.Equals("google.com", StringComparison.OrdinalIgnoreCase)) return false;
        return uri.AbsolutePath.TrimEnd('/') == "/ai" ||
            (uri.AbsolutePath == "/search" && uri.Query.TrimStart('?').Split('&').Contains("udm=50"));
    }

    internal static bool AcceptsImage(string? accept, bool camera)
    {
        if (camera) return false;
        return string.IsNullOrWhiteSpace(accept) ||
            accept.Split(',').Select(x => x.Trim()).Any(x =>
                x.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
                x.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                x.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                x.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                x == "*/*");
    }

    private static async Task<ILocator?> FindImageInputAsync(IPage page)
    {
        var inputs = page.Locator("input[type=file]:not([disabled])");
        int count = await inputs.CountAsync();
        ILocator? unspecified = null;
        for (int i = 0; i < count; i++)
        {
            var input = inputs.Nth(i);
            var accept = await input.GetAttributeAsync("accept");
            var camera = await input.GetAttributeAsync("capture") is not null;
            if (!AcceptsImage(accept, camera)) continue;
            if (!string.IsNullOrWhiteSpace(accept)) return input;
            if (count == 1) unspecified = input;
        }
        return unspecified;
    }

    private static async Task<ILocator?> FindVisibleControlAsync(IPage page, Regex names)
    {
        foreach (var role in new[] { AriaRole.Button, AriaRole.Menuitem })
        {
            var controls = page.GetByRole(role, new() { NameRegex = names });
            int count = await controls.CountAsync();
            for (int i = 0; i < count; i++)
            {
                var control = controls.Nth(i);
                if (await control.IsVisibleAsync() && await control.IsEnabledAsync()) return control;
            }
        }
        return null;
    }

    private static async Task<bool> TryFileChooserAsync(IPage page, ILocator control, FilePayload payload)
    {
        try
        {
            var chooser = await page.RunAndWaitForFileChooserAsync(
                () => control.ClickAsync(new() { Timeout = 2500 }), new() { Timeout = 1800 });
            if (!IsGoogleAiPage(page.Url)) return false;
            await chooser.SetFilesAsync(payload, new() { Timeout = 5000 });
            return true;
        }
        catch (PlaywrightException)
        {
            // The first button may merely open the attachment menu. Retry on its newly created controls.
            return false;
        }
    }

    private static async Task OfferManualSaveAsync(byte[] png, string details)
    {
        var app = System.Windows.Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted) return;
        try
        {
            await app.Dispatcher.InvokeAsync(() =>
            {
                bool ru = LocalizationService.CurrentLanguageCode == "ru";
                var message = ru
                    ? "Не удалось автоматически прикрепить изображение в Google AI Mode.\n" +
                      "Если требуется, войдите в Google в открывшемся браузере. Сохранить снимок для ручной загрузки?\n\n"
                    : "Could not automatically attach the image in Google AI Mode.\n" +
                      "Sign in if required. Save the image for manual upload?\n\n";
                if (System.Windows.MessageBox.Show(message + details, "OddSnap — Google AI",
                        System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes)
                    return;
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "PNG (*.png)|*.png", FileName = "screenshot.png", DefaultExt = ".png"
                };
                if (dialog.ShowDialog() == true) File.WriteAllBytes(dialog.FileName, png);
            });
        }
        catch (Exception ex) { AppDiagnostics.LogWarning("capture.google-ai-fallback", ex.Message, ex); }
    }
}
