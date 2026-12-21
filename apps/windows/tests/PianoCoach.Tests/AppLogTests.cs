using PianoCoach.App;
using PianoCoach.Input;
using PianoCoach.Practice;

namespace PianoCoach.Tests;

/// <summary>
/// The app's failure guard (<see cref="AppLog.Guard"/>): a note or UI callback that throws is logged and reported, and
/// the app goes on. Before it, such an exception escaped a UI dispatcher callback and Windows closed the app (a stowed
/// exception, 0xc000027b), freezing it while the crash dump was written.
/// </summary>
public sealed class AppLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pc-applog-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    [Trait("Regression", "#177")]
    public async Task FailingNoteIsLoggedAndReportedAndLaterNotesStillHandled()
    {
        // A fake piano plays three notes as raw MIDI; the app's input path queues them and drains them on the "UI thread".
        var piano = new FakePiano([new FakeStep(0, FakeStepKind.NoteOn, 60, 64), new FakeStep(0, FakeStepKind.NoteOn, 62, 64), new FakeStep(0, FakeStepKind.NoteOn, 64, 64)], (_, _) => Task.CompletedTask);
        long clock = 0;
        var inbox = new InputInbox<NoteMessage>(() => ++clock);
        piano.MessageSent += bytes =>
        {
            if (MidiParser.ParseMidi1(bytes) is { IsPlayedNote: true } note)
            {
                inbox.Add(note);
            }
        };
        await piano.PlayAsync(CancellationToken.None);

        var log = new AppLog(_dir);
        var handled = new List<int>();
        var reported = new List<string>();
        var watermark = inbox.Drain((_, note) => log.Guard($"Note {note.Pitch}", () =>
        {
            handled.Add(note.Pitch);
            if (note.Pitch == 62)
            {
                throw new KeyNotFoundException("no drawn note for the current event");
            }
        }, (where, e) => reported.Add($"{where}: {e.Message}")));

        Assert.Equal([60, 62, 64], handled);
        Assert.Equal(["Note 62: no drawn note for the current event"], reported);
        Assert.Equal(clock, watermark); // time still advances past the failed note
        var text = File.ReadAllText(log.CurrentFile);
        Assert.Contains("ERROR", text);
        Assert.Contains("Note 62: System.Collections.Generic.KeyNotFoundException: no drawn note for the current event", text);
        Assert.Contains(nameof(FailingNoteIsLoggedAndReportedAndLaterNotesStillHandled), text); // the stack
    }

    [Fact]
    [Trait("Regression", "#177")]
    public void FailureWhileReportingIsOnlyLogged()
    {
        var log = new AppLog(_dir);

        var ok = log.Guard("Tick", () => throw new InvalidOperationException("first"), (_, _) => throw new InvalidOperationException("second"));

        Assert.False(ok);
        var text = File.ReadAllText(log.CurrentFile);
        Assert.Contains("Tick: System.InvalidOperationException: first", text);
        Assert.Contains("Tick (reporting it): System.InvalidOperationException: second", text);
    }

    [Fact]
    public void WritingNeverThrowsAndOldLogsAreRemoved()
    {
        var now = new DateTimeOffset(2026, 12, 3, 20, 50, 0, TimeSpan.Zero);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, $"app-{now.AddDays(-AppLog.KeepDays - 1):yyyyMMdd}.log"), "old");
        File.WriteAllText(Path.Combine(_dir, $"app-{now.AddDays(-AppLog.KeepDays):yyyyMMdd}.log"), "kept");

        new AppLog(_dir, () => now).Info("Loading score \"Clair de lune\"");

        Assert.Equal(
            [$"app-{now.AddDays(-AppLog.KeepDays):yyyyMMdd}.log", "app-20261203.log"],
            Directory.GetFiles(_dir).Select(Path.GetFileName).Order());
        // A log folder that cannot be created (a file is in the way) is no failure of its own.
        var blocked = Path.Combine(_dir, "app-20261203.log");
        new AppLog(blocked).Error("Input", new InvalidOperationException("x"));
    }
}
