using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PianoCoach.Practice;
using PianoCoach.Score;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace PianoCoach.App;

/// <summary>
/// Import from image/PDF: tools/omr/omr.py runs Audiveris (installed separately, AGPL, never bundled) and the result is
/// proof-read, added to the library or saved. Imported scores can be fixed in MuseScore or Audiveris; the score
/// reloads, at the same place, when the file changes.
/// </summary>
public sealed partial class MainWindow
{
    private static string ProofReadTitle => Strings.Get("ProofReadTitle");

    private static string ProofReadText => Strings.Get("ProofReadText");

    // The editors' own (English) menu paths, named in the notices that send the user there.
    private const string MuseScoreExportMenu = "File ▸ Export ▸ MusicXML";
    private const string AudiverisExportMenu = "Book ▸ Export book";
    private const string AudiverisSaveMenu = "Book ▸ Save book";

    private static readonly string[] OmrTypes = [".png", ".jpg", ".jpeg", ".tif", ".tiff", ".pdf"];

    private ScoreFileWatch? _scoreWatch;
    private ScoreFileWatch? _exportWatch;

    private static string OmrScript => Path.Combine(AppContext.BaseDirectory, "omr", "omr.py");

    /// <summary>%LOCALAPPDATA%\PianoCoach\Omr: one folder per recognition, with the Audiveris project used to fix it.</summary>
    private static string OmrWorkDir => Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(ImportedScoresDir))!, "Omr");

    private ScoreEntry? SelectedImported => _selection.CurrentKey as ScoreEntry is { Imported: true } e ? e : null;

    private async void OnOmrImport(object sender, RoutedEventArgs e)
    {
        if (_loader is not { } loader)
        {
            return;
        }

        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var type in OmrTypes)
        {
            picker.FileTypeFilter.Add(type);
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return;
        }

        SetImportEnabled(false);
        await Task.Run(DeletePendingOmrFolders);
        string? work = null;
        try
        {
            var stem = Path.GetFileNameWithoutExtension(file.Name);
            work = Path.Combine(OmrWorkDir, $"{ScoreImport.StoredName(stem, [])[..^(ScoreImport.Extension.Length + 1)]}-{DateTime.Now:yyyyMMdd-HHmmss}");
            var (result, enlarged, scores, problems, repairs) = await RecogniseAsync(loader, file.Path, file.Name, work);
            if (result is null)
            {
                return; // cancelled
            }

            if (!result.Ok)
            {
                if (KeepFailureLog(work, result.Log) is { } kept)
                {
                    result = result with { Log = kept };
                }

                await ShowOmrFailureAsync(file.Name, result, enlarged);
                return;
            }

            if (await ReviewAsync(file, result, scores, [.. result.Errors, .. problems], repairs) is { } added)
            {
                work = null; // kept: the Audiveris project is needed to fix the recognition later
                ScoreBox.SelectedItem = added;
                ShowProofReadNotice();
            }
        }
        finally
        {
            if (work is not null)
            {
                await DeleteDirectoryAsync(work);
            }

            SetImportEnabled(true);
        }
    }

    /// <summary>A copy of the Audiveris log of a failed recognition that outlives its work folder; null if there is none.</summary>
    private static string? KeepFailureLog(string work, string? log)
    {
        try
        {
            return OmrLogs.KeepFailure(work, Path.Combine(OmrWorkDir, "failed"), log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Removes a recognition folder. Just after a cancel, Audiveris may still hold its log while its Java process
    /// exits, so this tries again for a few seconds; a folder still held is listed and removed later
    /// (<see cref="DeletePendingOmrFolders"/>: shortly after, before the next recognition and at the next start).
    /// </summary>
    private static async Task DeleteDirectoryAsync(string dir)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(300);
            }
        }

        try
        {
            OmrLogs.MarkForDeletion(OmrWorkDir, dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // nothing more can be done now
        }

        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 6 && DeletePendingOmrFolders() > 0; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(10));
            }
        });
    }

    /// <summary>Removes the recognition folders that could not be removed before; returns how many are still held.</summary>
    private static int DeletePendingOmrFolders()
    {
        try
        {
            return OmrLogs.DeletePending(OmrWorkDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    /// <summary>After a recognised score is added: compare it with the original, with the ways to fix it at hand.</summary>
    private void ShowProofReadNotice()
    {
        Show(InfoBarSeverity.Warning, ProofReadTitle, Strings.Get("ProofReadShort"));
        var fix = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = Strings.Get("EditInMuseScore") };
        edit.Click += OnEditInMuseScore;
        var audiveris = new MenuFlyoutItem { Text = Strings.Get("FixInAudiveris") };
        audiveris.Click += OnFixInAudiveris;
        var again = new MenuFlyoutItem { Text = Strings.Get("ImportAgainImage") };
        again.Click += OnOmrImport;
        fix.Items.Add(edit);
        fix.Items.Add(audiveris);
        fix.Items.Add(again);
        Notice.ActionButton = new DropDownButton { Content = Strings.Get("FixWord"), Flyout = fix };
    }

    /// <summary>
    /// Runs the wrapper behind a progress dialog and reads its scores; a null result if the user cancelled, and a failed
    /// one ("no-output") when no score can be practised. An image whose staff lines are too close together for Audiveris
    /// is enlarged first, or once more after Audiveris reports a too low interline; an enlarged image that still fails is
    /// tried once more with its faint lines darkened.
    /// </summary>
    private async Task<Recognition> RecogniseAsync(ScoreLoader loader, string source, string name, string work)
    {
        var status = new TextBlock { Text = Strings.Get("StartingAudiveris"), TextWrapping = TextWrapping.Wrap };
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, IsIndeterminate = true };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
            Title = Strings.Format("ReadingName", name),
            Content = new StackPanel
            {
                Spacing = 12,
                MinWidth = 420,
                Children =
                {
                    status,
                    bar,
                    new TextBlock { Text = Strings.Get("AudiverisTime"), Style = ThemeTokens.Style("PcSecondaryText"), TextWrapping = TextWrapping.Wrap },
                },
            },
            CloseButtonText = Strings.Get("Cancel"),
        };
        using var cancel = new CancellationTokenSource();
        var progress = new Progress<OmrProgress>(p =>
        {
            bar.IsIndeterminate = p.Fraction <= 0;
            bar.Value = p.Fraction;
            var page = p.Sheets > 1 ? Strings.Format("OmrPage", p.Sheet, p.Sheets) : "";
            status.Text = Strings.Format("Recognising", page, StepName(p.Step), p.Fraction);
        });
        var run = RunAsync();
        var shown = dialog.ShowAsync().AsTask();
        var first = await Task.WhenAny(run, shown);
        if (first == shown)
        {
            await cancel.CancelAsync();
            await run;
            return new Recognition(null, null, [], [], []);
        }

        dialog.Hide();
        await shown;
        return await run;

        async Task<Recognition> RunAsync()
        {
            var inputs = InputDir(work);
            Enlarged? enlarged = null;
            Rendered? rendered = null;
            if (IsPdf(source))
            {
                rendered = await RenderPdfAsync(source, inputs, s => status.Text = s, cancel.Token);
            }
            else
            {
                enlarged = await EnlargeAsync(source, inputs, null, darken: false, s => status.Text = s, cancel.Token);
            }

            if (cancel.IsCancellationRequested)
            {
                return new Recognition(null, null, [], [], []);
            }

            var attempt = await ReadAsync(rendered?.Path ?? enlarged?.Path ?? source, enlarged, rendered?.MaxPixels);
            if (enlarged is null && rendered is null && attempt.Result is { Code: OmrResult.LowResolution, Interline: { } px })
            {
                attempt = await RetryAsync(attempt, px, darken: false);
            }

            // Faint one-pixel lines of a small screenshot may fade into the paper once enlarged; darken them and try again.
            if (attempt is { Enlarged: { Darkened: false } plain, Result.Ok: false })
            {
                attempt = await RetryAsync(attempt, plain.Interline, darken: true);
            }

            return attempt;
        }

        async Task<Recognition> ReadAsync(string image, Enlarged? enlarged, long? pagePixels)
        {
            var limit = OmrResolution.StepTimeout(pagePixels ?? await PagePixelsAsync(image));
            var result = await OmrRunner.RunAsync(OmrScript, image, work, progress, cancel: cancel.Token, stepTimeout: limit);
            if (result is { Code: OmrResult.StepTimeout } && !cancel.IsCancellationRequested)
            {
                // A step that ran out of time often finishes on a second run (a warm Java, a less busy computer); give it longer, once.
                limit = OmrResolution.LongerStepTimeout(limit);
                bar.IsIndeterminate = true;
                status.Text = Strings.Format("OmrTimedOut", result.TimedOut?.Step ?? "?", limit / 60.0);
                ClearOutputs(work);
                result = await OmrRunner.RunAsync(OmrScript, image, work, progress, cancel: cancel.Token, stepTimeout: limit);
            }

            if (!result.Ok)
            {
                return new Recognition(result, enlarged, [], [], []);
            }

            var (scores, problems, repairs) = await ReadOutputsAsync(NewScoreLoad(loader), result);
            if (scores.Count == 0)
            {
                return new Recognition(result with { Ok = false, Code = "no-output", Message = Strings.Get("OmrNoScore"), Errors = [.. result.Errors, .. problems] }, enlarged, [], [], []);
            }

            // A poor image can be read "successfully" into a fragment of the piece; that is not added as the piece.
            status.Text = Strings.Get("CheckingRecognised");
            var staves = await CountStavesAsync(image, cancel.Token);
            var systems = OmrCompleteness.AudiverisSystems(ReadLog(result.Log));
            return OmrCompleteness.Incomplete(staves, systems, scores.Select(s => s.Text)) is { } why
                ? new Recognition(result with { Ok = false, Code = OmrResult.Incomplete, Message = IncompleteMessage(enlarged), Errors = [why, .. result.Errors] }, enlarged, [], [], [])
                : new Recognition(result, enlarged, scores, problems, repairs);
        }

        async Task<Recognition> RetryAsync(Recognition failed, double interline, bool darken)
        {
            if (cancel.IsCancellationRequested || failed.Result?.Code is OmrResult.Cancelled)
            {
                return failed;
            }

            bar.IsIndeterminate = true;
            TryDeleteDirectory(work); // a fresh Audiveris book for the new image
            return await EnlargeAsync(source, InputDir(work), interline, darken, s => status.Text = s, cancel.Token) is { } retry && !cancel.IsCancellationRequested
                ? await ReadAsync(retry.Path, retry, (long)retry.ToWidth * retry.ToHeight)
                : failed;
        }
    }

    private static bool IsPdf(string path) => string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    private static string IncompleteMessage(Enlarged? enlarged) => enlarged is not null
        ? "This image's resolution is too low to recognise reliably, so it was not added. Please use a clearer image (a scan or PDF at 300 dpi)."
        : "Audiveris recognised only part of the score, so it was not added. Please use a clearer image (a scan or PDF at 300 dpi).";

    private static string ReadLog(string? log)
    {
        try
        {
            return log is not null && File.Exists(log) ? File.ReadAllText(log) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>
    /// The staves on the pages of the image Audiveris read (<see cref="OmrCompleteness.CountStaves"/>), 0 for a PDF or
    /// an unreadable file. Each page is decoded at most 4 megapixels, whatever the size of the file.
    /// </summary>
    private static async Task<int> CountStavesAsync(string path, CancellationToken cancel)
    {
        const double MaxPixels = 4_000_000;
        if (IsPdf(path))
        {
            return 0;
        }

        try
        {
            using var input = File.OpenRead(path);
            var decoder = await BitmapDecoder.CreateAsync(input.AsRandomAccessStream());
            var staves = 0;
            for (uint i = 0; i < decoder.FrameCount && !cancel.IsCancellationRequested; i++)
            {
                var frame = await decoder.GetFrameAsync(i);
                var factor = Math.Min(1, Math.Sqrt(MaxPixels / ((double)frame.PixelWidth * frame.PixelHeight)));
                var (width, height) = (Math.Max(1, (int)(frame.PixelWidth * factor)), Math.Max(1, (int)(frame.PixelHeight * factor)));
                var bgra = (await frame.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8, // WIC rejects Gray8 with scaling
                    BitmapAlphaMode.Premultiplied,
                    new BitmapTransform { ScaledWidth = (uint)width, ScaledHeight = (uint)height, InterpolationMode = BitmapInterpolationMode.Fant },
                    ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.DoNotColorManage)).DetachPixelData();
                staves += await Task.Run(() => OmrCompleteness.CountStaves(Gray(bgra), width, height), cancel);
            }

            return staves;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException or OperationCanceledException)
        {
            return 0;
        }
    }

    /// <summary>Luma of premultiplied BGRA pixels, transparent pixels white (as Audiveris sees them).</summary>
    private static byte[] Gray(byte[] bgra)
    {
        var gray = new byte[bgra.Length / 4];
        for (var p = 0; p < gray.Length; p++)
        {
            var o = p * 4;
            var luma = ((bgra[o] * 114) + (bgra[o + 1] * 587) + (bgra[o + 2] * 299)) / 1000;
            gray[p] = (byte)Math.Min(255, luma + 255 - bgra[o + 3]);
        }

        return gray;
    }
    /// <summary>The images Audiveris reads (enlarged or rendered from a PDF) are kept here, apart from its outputs.</summary>
    private static string InputDir(string work) => Path.Combine(work, "input");

    /// <summary>Removes what Audiveris wrote into a work folder (its book, exports and logs), keeping the input images.</summary>
    private static void ClearOutputs(string work)
    {
        if (!Directory.Exists(work))
        {
            return;
        }

        foreach (var entry in new DirectoryInfo(work).EnumerateFileSystemInfos())
        {
            try
            {
                if (entry is DirectoryInfo dir)
                {
                    if (!string.Equals(dir.FullName, Path.GetFullPath(InputDir(work)), StringComparison.OrdinalIgnoreCase))
                    {
                        dir.Delete(true);
                    }
                }
                else
                {
                    entry.Delete();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Audiveris overwrites what is left.
            }
        }
    }

    /// <summary>The pixels of the largest page of an image file; an A4 page at 300 dpi when they cannot be read (a PDF, an odd file).</summary>
    private static async Task<long> PagePixelsAsync(string path)
    {
        const long A4At300Dpi = 2480L * 3508;
        if (IsPdf(path))
        {
            return A4At300Dpi;
        }

        try
        {
            using var input = File.OpenRead(path);
            var decoder = await BitmapDecoder.CreateAsync(input.AsRandomAccessStream());
            long largest = 0;
            for (uint i = 0; i < decoder.FrameCount; i++)
            {
                var frame = await decoder.GetFrameAsync(i);
                largest = Math.Max(largest, (long)frame.PixelWidth * frame.PixelHeight);
            }

            return largest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            return A4At300Dpi;
        }
    }

    /// <summary>A PDF rendered page by page at 400 dpi into one multi-page grayscale TIFF at Path; MaxPixels is its largest page.</summary>
    private sealed record Rendered(string Path, int Pages, long MaxPixels);

    /// <summary>
    /// Renders a PDF at 400 dpi with Windows' own PDF renderer, for Audiveris to read as images: reading the PDF itself,
    /// Audiveris dropped notes that are printed on the page (Canon in D: 92 of 95 notes, its last measure missing); at
    /// 400 dpi it reads 94 of 95 and every measure. At 300 dpi the rendered page reads no better than the PDF itself. A page larger than
    /// Audiveris accepts is rendered smaller. Null if the PDF cannot be rendered (protected, damaged): Audiveris reads it.
    /// </summary>
    private static async Task<Rendered?> RenderPdfAsync(string source, string dir, Action<string> report, CancellationToken cancel)
    {
        const double Dpi = 400;
        var path = Path.Combine(dir, Path.GetFileNameWithoutExtension(source) + ".tif");
        try
        {
            report("Preparing the PDF pages…");
            var pdf = await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(source));
            if (pdf.PageCount == 0)
            {
                return null;
            }

            Directory.CreateDirectory(dir);
            long largest = 0;
            using (var output = File.Create(path))
            {
                var options = new BitmapPropertySet { { "TiffCompressionMethod", new BitmapTypedValue((byte)4, PropertyType.UInt8) } }; // WICTiffCompressionLZW; 3 would be CCITT G4 (1-bit)
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.TiffEncoderId, output.AsRandomAccessStream(), options);
                for (uint i = 0; i < pdf.PageCount; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    report(pdf.PageCount > 1 ? $"Preparing page {i + 1} of {pdf.PageCount}…" : "Preparing the page…");
                    using var page = pdf.GetPage(i);

                    // Size is in device-independent pixels, 96 per inch.
                    var factor = Math.Min(Dpi / 96, Math.Sqrt(OmrResolution.MaxPixels / (page.Size.Width * page.Size.Height)));
                    var (width, height) = ((uint)Math.Floor(page.Size.Width * factor), (uint)Math.Floor(page.Size.Height * factor));
                    using var png = new InMemoryRandomAccessStream();
                    await page.RenderToStreamAsync(png, new PdfPageRenderOptions { DestinationWidth = width, DestinationHeight = height, BackgroundColor = Microsoft.UI.Colors.White });
                    var decoder = await BitmapDecoder.CreateAsync(png);
                    (width, height) = (decoder.PixelWidth, decoder.PixelHeight);
                    var bgra = (await decoder.GetPixelDataAsync(
                        BitmapPixelFormat.Bgra8,
                        BitmapAlphaMode.Premultiplied,
                        new BitmapTransform(),
                        ExifOrientationMode.IgnoreExifOrientation,
                        ColorManagementMode.DoNotColorManage)).DetachPixelData();
                    var gray = await Task.Run(() => ToGrayBgra(bgra), cancel);
                    if (i > 0)
                    {
                        await encoder.GoToNextFrameAsync();
                    }

                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, Dpi, Dpi, gray);
                    largest = Math.Max(largest, (long)width * height);
                }

                await encoder.FlushAsync();
            }

            return new Rendered(path, (int)pdf.PageCount, largest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException or OperationCanceledException)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Removed with the work folder.
            }

            return null;
        }

        // Gray, opaque, on white paper: what Audiveris binarizes.
        static byte[] ToGrayBgra(byte[] bgra)
        {
            for (var o = 0; o < bgra.Length; o += 4)
            {
                var white = 255 - bgra[o + 3];
                var luma = ((bgra[o] * 114) + (bgra[o + 1] * 587) + (bgra[o + 2] * 299)) / 1000;
                bgra[o] = bgra[o + 1] = bgra[o + 2] = (byte)Math.Min(255, luma + white);
                bgra[o + 3] = 255;
            }

            return bgra;
        }
    }

    /// <summary>An attempt to read an image: the wrapper's result (null if cancelled), the image read, and its scores.</summary>
    private sealed record Recognition(OmrResult? Result, Enlarged? Enlarged, List<(OmrOutput Output, string Text)> Scores, List<string> Problems, List<string> Repairs);

    /// <summary>An image enlarged before recognition, from Width × Height to the size of the copy at Path, with darkened ink.</summary>
    private sealed record Enlarged(string Path, int Width, int Height, int ToWidth, int ToHeight, double Interline, bool Darkened);

    /// <summary>
    /// A copy of an image (not a PDF: <see cref="RenderPdfAsync"/> renders those at 400 dpi) enlarged with cubic interpolation when its
    /// staff interline (estimated, or as Audiveris reported) is too small to read, its faint ink darkened when asked
    /// (<see cref="OmrResolution.ToneCurve"/>); null when it is not needed or not possible. Transparent pixels are made
    /// white, as Audiveris sees them.
    /// </summary>
    private static async Task<Enlarged?> EnlargeAsync(string source, string work, double? reported, bool darken, Action<string> report, CancellationToken cancel)
    {
        if (IsPdf(source))
        {
            return null;
        }

        try
        {
            using var input = File.OpenRead(source);
            var decoder = await BitmapDecoder.CreateAsync(input.AsRandomAccessStream());
            if (decoder.FrameCount != 1)
            {
                return null;
            }

            int width = (int)decoder.PixelWidth, height = (int)decoder.PixelHeight;
            if (!OmrResolution.CanEnlarge(width, height))
            {
                return null; // already as large as Audiveris takes: not decoded here
            }

            double? interline = reported;
            if (interline is null)
            {
                report("Checking the image resolution…");
                var pixels = await Pixels(decoder, new BitmapTransform());
                interline = await Task.Run(() => OmrResolution.EstimateInterline(Gray(pixels), width, height), cancel);
            }

            var factor = interline is { } i ? OmrResolution.UpscaleFactor(i, width, height) : 1;
            if (factor <= 1 || cancel.IsCancellationRequested)
            {
                return null;
            }

            var (toWidth, toHeight) = OmrResolution.Scaled(width, height, factor);
            report(darken
                ? "Audiveris could not find the staves: darkening the faint staff lines and reading the image again…"
                : $"The staff lines are about {interline:0} pixels apart: enlarging the image to {toWidth} × {toHeight} pixels so Audiveris can read it…");
            var scaled = await Pixels(decoder, new BitmapTransform
            {
                ScaledWidth = (uint)toWidth,
                ScaledHeight = (uint)toHeight,
                InterpolationMode = BitmapInterpolationMode.Cubic,
            });
            if (!await Task.Run(() => Flatten(scaled, toWidth, toHeight, darken), cancel) && darken)
            {
                return null; // nothing to darken: the same image would fail the same way
            }

            Directory.CreateDirectory(work);
            var path = Path.Combine(work, Path.GetFileNameWithoutExtension(source) + ".png");
            using (var output = File.Create(path))
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output.AsRandomAccessStream());
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)toWidth, (uint)toHeight, 96, 96, scaled);
                await encoder.FlushAsync();
            }

            return new Enlarged(path, width, height, toWidth, toHeight, interline!.Value, darken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException or OperationCanceledException)
        {
            return null; // Audiveris reads the original and reports what it finds
        }

        static async Task<byte[]> Pixels(BitmapDecoder decoder, BitmapTransform transform) =>
            (await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.IgnoreExifOrientation, // as Audiveris reads the file
                ColorManagementMode.DoNotColorManage)).DetachPixelData();


        // Transparent pixels become white, as Audiveris sees them; faint ink is darkened when asked (OmrResolution.ToneCurve).
        static bool Flatten(byte[] bgra, int width, int height, bool darken)
        {
            for (var o = 0; o < bgra.Length; o += 4)
            {
                var white = 255 - bgra[o + 3];
                bgra[o] = (byte)Math.Min(255, bgra[o] + white);
                bgra[o + 1] = (byte)Math.Min(255, bgra[o + 1] + white);
                bgra[o + 2] = (byte)Math.Min(255, bgra[o + 2] + white);
                bgra[o + 3] = 255;
            }

            if (!darken)
            {
                return false;
            }

            var gray = Gray(bgra);
            if (OmrResolution.ToneCurve(gray, width, height) is not { } curve)
            {
                return false;
            }

            for (var p = 0; p < gray.Length; p++)
            {
                var o = p * 4;
                bgra[o] = bgra[o + 1] = bgra[o + 2] = curve[gray[p]];
            }

            return true;
        }
    }

    private static string StepName(string step) => step switch
    {
        "START" or "LOAD" => Strings.Get("OmrStepLoading"),
        "BINARY" or "SCALE" or "GRID" => Strings.Get("OmrStepStaves"),
        "HEADERS" => Strings.Get("OmrStepClefs"),
        "STEM_SEEDS" or "BEAMS" or "LEDGERS" or "HEADS" or "STEMS" or "REDUCTION" or "CUE_BEAMS" => Strings.Get("OmrStepNotes"),
        "TEXTS" => Strings.Get("OmrStepText"),
        "MEASURES" or "CHORDS" or "CURVES" or "SYMBOLS" or "LINKS" => Strings.Get("OmrStepMeasures"),
        "RHYTHMS" => Strings.Get("OmrStepRhythms"),
        "PAGE" => Strings.Get("OmrStepPage"),
        "EXPORT" => Strings.Get("OmrStepExport"),
        _ => step.ToLowerInvariant(),
    };

    /// <summary>
    /// Each movement Audiveris wrote, checked like any import (MusicXML that Verovio reads, with notes). A volta bracket
    /// without a repeat sign, which Audiveris may see in a plain barline, is left out and listed in Repairs.
    /// </summary>
    private static async Task<(List<(OmrOutput Output, string Text)> Scores, List<string> Problems, List<string> Repairs)> ReadOutputsAsync(Func<string, Task<ScoreDocument>> load, OmrResult result)
    {
        var scores = new List<(OmrOutput, string)>();
        var problems = new List<string>();
        var repairs = new List<string>();
        foreach (var output in result.Outputs)
        {
            var label = output.Movement > 0 ? $"Movement {output.Movement}" : "The score";
            try
            {
                var text = await Task.Run(() => ScoreImport.MusicXml(File.ReadAllBytes(output.Path)));
                var left = new List<string>();
                ScoreDocument doc;
                while (true)
                {
                    try
                    {
                        doc = await load(text);
                        break;
                    }
                    catch (UnsupportedScoreException ex) when (ex.OrphanVolta is { } v && left.Count < OmrRepair.MaxRepairs)
                    {
                        left.Add(ex.Message.Split(':')[0]);
                        var (first, last) = v;
                        var from = text;
                        text = await Task.Run(() => OmrRepair.WithoutEndings(from, first, last));
                    }
                }

                if (doc.Timeline.ExpectedEvents(Hands.Both).Any())
                {
                    scores.Add((output, text));
                    if (left.Count > 0)
                    {
                        var where = string.Join(", ", left).ToLowerInvariant();
                        repairs.Add($"{label}: a 1st/2nd-ending bracket was read at {where} without a repeat sign; it was left out, so those measures play once.");
                    }
                }
                else
                {
                    problems.Add($"{label} has no notes to practise.");
                }
            }
            catch (Exception ex) when (ex is ScoreImportException or FormatException or IOException or UnauthorizedAccessException)
            {
                problems.Add($"{label} could not be read: {ex.Message}");
            }
        }

        return (scores, problems, repairs);
    }

    private async Task ShowOmrFailureAsync(string name, OmrResult result, Enlarged? enlarged)
    {
        var title = result.Code switch
        {
            "audiveris-missing" => Strings.Get("NOmrInstallAudiveris"),
            OmrResult.PythonMissing => Strings.Get("NOmrInstallPython"),
            OmrResult.LowResolution => Strings.Get("NOmrLowResolution"),
            OmrResult.Incomplete when enlarged is not null => Strings.Get("NOmrLowResolution"),
            OmrResult.Incomplete => Strings.Get("NOmrIncomplete"),
            OmrResult.StepTimeout => Strings.Get("NOmrTimeout"),
            _ => Strings.Format("NCouldNotReadName", name),
        };
        var panel = new StackPanel { Spacing = 8, MaxWidth = 520 };
        panel.Children.Add(new TextBlock { Text = result.Message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (result is { Code: OmrResult.StepTimeout, TimedOut: { } late })
        {
            panel.Children.Add(new TextBlock
            {
                Text = Strings.Format("ReadTwice", late.Seconds / 60.0),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        if (enlarged is not null)
        {
            var still = result.Code == OmrResult.LowResolution ? Strings.Get("StaffTooClose") : "";
            panel.Children.Add(new TextBlock
            {
                Text = Strings.Format("Enlarged", name, enlarged.Width, enlarged.Height, enlarged.ToWidth, enlarged.ToHeight,
                    enlarged.Darkened ? Strings.Get("FaintDarkened") : "", still),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        foreach (var error in result.Errors.Where(er => !result.Message.Contains(er, StringComparison.Ordinal)).Take(8))
        {
            panel.Children.Add(new TextBlock { Text = "• " + error, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        }

        if (result.Code is "failed" or "no-output" or OmrResult.LowResolution or OmrResult.Incomplete)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Strings.Get("OmrAdvice"),
                TextWrapping = TextWrapping.Wrap,
                Style = ThemeTokens.Style("PcSecondaryText"),
            });
        }

        if (result.Log is { } log)
        {
            panel.Children.Add(new TextBlock { Text = Strings.Format("OmrLog", OmrLogs.Keep, log), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Style = ThemeTokens.Style("PcSecondaryText") });
        }

        await new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
            Title = title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            CloseButtonText = Strings.Get("OkButton"),
        }.ShowAsync();
    }

    /// <summary>Proof-read notice, problems, library details; "Add to my scores" stores every movement. Returns the first entry added, or null.</summary>
    private async Task<ScoreEntry?> ReviewAsync(StorageFile original, OmrResult result, List<(OmrOutput Output, string Text)> scores, List<string> problems, List<string> repairs)
    {
        var stem = Path.GetFileNameWithoutExtension(original.Name);
        var panel = new StackPanel { Spacing = 10, Width = 520 };
        panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = ProofReadTitle, Message = ProofReadText });
        var pages = result.Sheets > 0 ? Strings.Format("PagesCount", result.Sheets) : Strings.Get("TheFile");
        var movements = scores.Count == 1 ? Strings.Get("OneScore") : Strings.Format("ScoresPerMovement", scores.Count);
        panel.Children.Add(new TextBlock { Text = Strings.Format("AudiverisRead", pages, movements), TextWrapping = TextWrapping.Wrap });
        if (problems.Count > 0)
        {
            panel.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Error,
                Title = Strings.Get("SomeNotRead"),
                Message = string.Join("\n", problems.Take(6)),
            });
        }

        if (repairs.Count > 0)
        {
            panel.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Warning,
                Title = Strings.Get("ChangedAfterReading"),
                Message = string.Join("\n", repairs.Take(6)),
            });
        }

        if (result.Warnings.Count > 0)
        {
            panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Message = string.Join("\n", result.Warnings.Take(4)) });
        }

        var form = new ImportForm(stem, ScoreFacts.Read(scores[0].Text).Composer);
        form.AddTo(panel);

        var saveAs = new Button { Content = Strings.Get("SaveMusicXmlAs") };
        saveAs.Click += async (_, _) =>
        {
            foreach (var (output, text) in scores)
            {
                var name = output.Movement > 0 ? $"{stem} {output.Movement}" : stem;
                if (!await SaveMusicXmlAsAsync(name, text))
                {
                    break;
                }
            }
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { saveAs } };
        if (result.Book is { } book)
        {
            var fix = new Button { Content = Strings.Get("OpenInAudiveris") };
            ToolTipService.SetToolTip(fix, Strings.Get("OpenInAudiverisTip"));
            fix.Click += (_, _) => LaunchAudiveris(book, result.Audiveris);
            row.Children.Add(fix);
        }

        panel.Children.Add(row);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
            Title = Strings.Get("RecognisedScore"),
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = Strings.Get("AddToMyScores"),
            CloseButtonText = Strings.Get("Discard"),
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        var given = form.Meta("omr");
        var title = given.Title;
        ScoreEntry? first = null;
        try
        {
            foreach (var (output, text) in scores)
            {
                var suffix = scores.Count > 1 && output.Movement > 0 ? $" {output.Movement}" : "";
                var baseName = (title.En.Length > 0 ? title.En : title.Zh.Length > 0 ? title.Zh : stem) + suffix;
                var meta = given with
                {
                    Title = scores.Count > 1 && output.Movement > 0
                        ? new BilingualTitle(title.Zh.Length > 0 ? $"{title.Zh} {output.Movement}" : "", title.En.Length > 0 ? $"{title.En} {output.Movement}" : "")
                        : title,
                    Original = original.Path,
                    Book = result.Book,
                    Export = output.Path,
                };
                var (path, facts) = await Task.Run(() =>
                {
                    return (ScoreImport.Store(ImportedScoresDir, baseName + "." + ScoreImport.Extension, text, meta), ScoreFacts.Read(text));
                });
                var entry = ScoreEntry.Import(path, meta, facts);
                AddImported(entry);
                first ??= entry;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(InfoBarSeverity.Error, Strings.Get("NCouldNotAddScore"), ex.Message);
        }

        return first;
    }

    private async Task<bool> SaveMusicXmlAsAsync(string name, string text)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = name };
        picker.FileTypeChoices.Add("MusicXML", [".musicxml"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var target = await picker.PickSaveFileAsync();
        if (target is null)
        {
            return false;
        }

        try
        {
            await FileIO.WriteTextAsync(target, text, Windows.Storage.Streams.UnicodeEncoding.Utf8);
            Show(InfoBarSeverity.Success, Strings.Get("NSaved"), target.Path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(InfoBarSeverity.Error, Strings.Format("NCouldNotSaveName", target.Name), ex.Message);
            return false;
        }
    }

    private async void OnSaveScoreAs(object sender, RoutedEventArgs e)
    {
        if (SelectedImported is not { } entry)
        {
            return;
        }

        try
        {
            var text = await Task.Run(() => File.ReadAllText(entry.Path));
            await SaveMusicXmlAsAsync(Path.GetFileNameWithoutExtension(entry.Path), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(InfoBarSeverity.Error, Strings.Format("NCouldNotReadName", entry.Title), ex.Message);
        }
    }

    private void OnEditInMuseScore(object sender, RoutedEventArgs e)
    {
        if (SelectedImported is not { } entry)
        {
            return;
        }

        if (ExternalEditors.FindMuseScore() is not { } museScore)
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NMuseScoreMissing"), ExternalEditors.MuseScoreHint);
            return;
        }

        if (Launch(museScore, entry.Path))
        {
            Show(InfoBarSeverity.Informational, Strings.Get("NEditingInMuseScore"),
                Strings.Format("NEditingInMuseScoreBody", entry.Path, MuseScoreExportMenu));
        }
    }

    private void OnFixInAudiveris(object sender, RoutedEventArgs e)
    {
        if (SelectedImported is not { } entry)
        {
            return;
        }

        var meta = ScoreMeta.Load(entry.Path);
        if (meta?.Book is not { } book || !File.Exists(book))
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NNoAudiverisProject"),
                Strings.Get("NNoAudiverisProjectBody"));
            return;
        }

        LaunchAudiveris(book, null);
    }

    private void LaunchAudiveris(string book, string? known)
    {
        if (ExternalEditors.FindAudiveris(known) is not { } audiveris)
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NAudiverisMissing"), ExternalEditors.AudiverisHint);
            return;
        }

        if (Launch(audiveris, book))
        {
            Show(InfoBarSeverity.Informational, Strings.Get("NFixingInAudiveris"),
                Strings.Format("NFixingInAudiverisBody", AudiverisExportMenu, AudiverisSaveMenu));
        }
    }

    private bool Launch(string program, string file)
    {
        try
        {
            var start = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file)! };
            start.ArgumentList.Add(file);
            using var _ = Process.Start(start);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Show(InfoBarSeverity.Error, Strings.Format("NCouldNotStart", Path.GetFileNameWithoutExtension(program)), ex.Message);
            return false;
        }
    }

    // ---- Reload after an outside edit ----

    /// <summary>Watches the selected imported score (reload) and, if it was recognised, the MusicXML Audiveris exports (re-import).</summary>
    private void WatchSelected()
    {
        StopWatching();
        if (SelectedImported is not { } entry)
        {
            return;
        }

        try
        {
            _scoreWatch = new ScoreFileWatch(entry.Path, TimeSpan.FromMilliseconds(600));
            _scoreWatch.Changed += (watch, content) => OnUi("Re-import", () => _ = ReloadAsync(entry, content));
            if (ScoreMeta.Load(entry.Path)?.Export is { } export && Directory.Exists(Path.GetDirectoryName(export)))
            {
                _exportWatch = new ScoreFileWatch(export, TimeSpan.FromSeconds(1));
                _exportWatch.Changed += (_, content) => Reimport(entry, content);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Show(InfoBarSeverity.Warning, Strings.Get("NNoAutoReload"), ex.Message);
        }
    }

    private void StopWatching()
    {
        _scoreWatch?.Dispose();
        _exportWatch?.Dispose();
        _scoreWatch = _exportWatch = null;
    }

    /// <summary>Audiveris exported again after a fix: the stored score is replaced, which reloads it.</summary>
    private void Reimport(ScoreEntry entry, byte[] content)
    {
        try
        {
            ScoreImport.Overwrite(entry.Path, ScoreImport.MusicXml(content));
        }
        catch (Exception ex) when (ex is ScoreImportException or IOException or UnauthorizedAccessException)
        {
            OnUi("Re-import", () => Show(InfoBarSeverity.Warning, Strings.Get("NCouldNotReimport"), ex.Message));
        }
    }

    private async Task ReloadAsync(ScoreEntry entry, byte[] content)
    {
        if (_loader is not { } loader || _closed || _selection.Loading || !Equals(_selection.CurrentKey, entry))
        {
            return;
        }

        if (_quickFix is { } quick)
        {
            string? text = null;
            try
            {
                text = await Task.Run(() => ScoreImport.MusicXml(content));
            }
            catch (ScoreImportException)
            {
            }

            if (text == _quickFixOnDisk)
            {
                return; // a late or repeated change notice for the version quick fix is editing
            }

            if (quick.Dirty)
            {
                Show(InfoBarSeverity.Warning, Strings.Format("NChangedElsewhere", entry.Title), Strings.Get("NChangedElsewhereBody"));
                return;
            }

            StopQuickFix(); // nothing unsaved: show the other program's version
        }

        var place = new PracticePlace(SectionCheck.IsChecked == true, (int)FromBox.Value, (int)ToBox.Value, (int)FromPassBox.Value, Score.ScrollOffset, Score.Following);
        ScoreDocument doc;
        try
        {
            var text = await Task.Run(() => ScoreImport.MusicXml(content));
            doc = await LoadWithFingeringAsync(loader, entry, text);
            if (!doc.Timeline.ExpectedEvents(Hands.Both).Any())
            {
                throw new FormatException("The score has no notes to practise.");
            }
        }
        catch (Exception ex) when (ex is ScoreImportException or FormatException or ObjectDisposedException)
        {
            Show(InfoBarSeverity.Warning, Strings.Format("NChangedUnreadable", entry.Title), Strings.Format("NChangedUnreadableBody", ex.Message));
            return;
        }

        if (_closed || _selection.Loading || !Equals(_selection.CurrentKey, entry))
        {
            return;
        }

        if (_demo.Active)
        {
            _demoStoppedBy = "score reloaded";
            _demo.Stop();
        }

        CommitScore(doc, place);
        Show(InfoBarSeverity.Success, Strings.Format("NReloadedName", entry.Title), Strings.Get("NReloadedBody"));
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover recognition folder is harmless.
        }
    }

    /// <summary>What the file says, above the import form: "4/4 · C major · 16 measures · 1:04 at 60 BPM".</summary>
    private static string ImportFactsText(ScoreFacts facts)
    {
        var parts = new List<string> { facts.Metre };
        if (facts.Key.Length > 0)
        {
            parts.Add(facts.Key);
        }

        if (facts.Measures > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{facts.Measures} measures"));
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{facts.DurationSeconds / 60}:{facts.DurationSeconds % 60:00} at {facts.Tempo:0.#} BPM"));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The library details asked for on import (docs/ux.md): both titles, composer, level and tags. A prefilled title or
    /// composer goes in the Chinese box if it has Chinese characters, else the English one; "小星星 / Twinkle" fills both.
    /// </summary>
    private sealed class ImportForm
    {
        private readonly TextBox _zh = new() { Header = Strings.Get("ChineseTitle"), PlaceholderText = "小星星" };
        private readonly TextBox _en = new() { Header = Strings.Get("EnglishTitle") };
        private readonly TextBox _composerZh = new() { Header = Strings.Get("ComposerChinese") };
        private readonly TextBox _composerEn = new() { Header = Strings.Get("Composer"), PlaceholderText = "Traditional" };
        private readonly ComboBox _level = new() { Header = Strings.Get("Level"), MinWidth = 160 };
        private readonly TextBox _tags = new() { Header = Strings.Get("Tags"), PlaceholderText = "folk, hands-together", MinWidth = 340 };

        public ImportForm(string title, string composer)
        {
            Fill(_zh, _en, title);
            Fill(_composerZh, _composerEn, composer);
            _level.Items.Add(Strings.Get("Unrated"));
            for (var l = 1; l <= 6; l++)
            {
                _level.Items.Add(string.Create(CultureInfo.InvariantCulture, $"{l}"));
            }

            _level.SelectedIndex = 0;
            AutomationProperties.SetAutomationId(_zh, "OmrTitleZh");
            AutomationProperties.SetAutomationId(_en, "OmrTitleEn");
            AutomationProperties.SetAutomationId(_composerZh, "OmrComposerZh");
            AutomationProperties.SetAutomationId(_composerEn, "OmrComposerEn");
            AutomationProperties.SetAutomationId(_level, "OmrLevel");
            AutomationProperties.SetAutomationId(_tags, "OmrTags");
        }

        public void AddTo(Panel panel)
        {
            panel.Children.Add(_zh);
            panel.Children.Add(_en);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _composerEn, _composerZh } });
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _level, _tags } });
            _composerEn.MinWidth = _composerZh.MinWidth = 250;
        }

        public ScoreMeta Meta(string origin) => new()
        {
            Title = new BilingualTitle(_zh.Text.Trim(), _en.Text.Trim()),
            Composer = new BilingualTitle(_composerZh.Text.Trim(), _composerEn.Text.Trim()),
            Level = _level.SelectedIndex > 0 ? _level.SelectedIndex : null,
            Tags = ScoreMeta.ParseTags(_tags.Text),
            Origin = origin,
        };

        private static void Fill(TextBox zh, TextBox en, string text)
        {
            var halves = text.Split('/', 2, StringSplitOptions.TrimEntries);
            if (halves.Length == 2 && HasChinese(halves[0]) && !HasChinese(halves[1]))
            {
                (zh.Text, en.Text) = (halves[0], halves[1]);
            }
            else
            {
                (HasChinese(text) ? zh : en).Text = text;
            }
        }

        private static bool HasChinese(string text) => text.Any(c => c is >= '\u4e00' and <= '\u9fff' or >= '\u3400' and <= '\u4dbf');
    }
}
