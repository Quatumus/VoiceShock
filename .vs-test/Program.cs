using System.Diagnostics;
using VoiceShock.Data;
using VoiceShock.Models;

// Measure how much DB work a plain read + a toggle cause, to confirm the
// auto-save isn't doing redundant work on EF materialization.

var dbFile = "voiceshock.db";
if (File.Exists(dbFile)) File.Delete(dbFile);

int wordId;
using (var db = new AppDbContext())
{
    var w = new Word { Text = "water", Enabled = true, Duration = 1000, Intensity = 50, TimerEnabled = true, TimerSeconds = 60 };
    db.Words.Add(w);
    db.SaveChanges();
    wordId = w.Id;
}

// Watch the DB file's last-write time to count how many writes a read causes.
File.Delete(dbFile + ".watch");

// A) Plain read (simulates the 1s timer tick: db.Words.Where(...).ToList()).
{
    var before = File.GetLastWriteTimeUtc(dbFile);
    Thread.Sleep(30); // ensure timestamp granularity
    using var db = new AppDbContext();
    var timed = db.Words.Where(x => x.Enabled && x.TimerEnabled).ToList();
    var after = File.GetLastWriteTimeUtc(dbFile);
    Console.WriteLine($"[measure] plain read: {timed.Count} word(s); db modified during read = {(after > before ? "YES (redundant write)" : "no")}");
}

// B) Real toggle (user turns Enabled off).
{
    using var db = new AppDbContext();
    var w = db.Words.First(x => x.Id == wordId);
    w.Enabled = false;
}
using (var db = new AppDbContext())
{
    var w = db.Words.First(x => x.Id == wordId);
    Console.WriteLine($"[measure] after toggle: Enabled={w.Enabled} (expected False)");
}

Console.WriteLine("[measure] done");