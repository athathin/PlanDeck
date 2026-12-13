using System.Security.Cryptography;
using System.Text.Json;
using PlanDeck.Services;

namespace PlanDeck.Phone;

/// <summary>
/// What the phone gets (GET /api/plan) and what it sends back (POST /api/changes). Pure: no sockets, no windows (PhoneTests).
/// Times are local, as in plan.json ("2026-12-10T13:00:00", days "2026-12-10", times "16:00:00"); repeat kinds and weekdays
/// are numbers (Frequency 0..4, DayOfWeek 0 = Sunday).
/// </summary>
internal static class Snapshot
{
    public sealed record PhoneNote(string Id, string Text, string Color, bool Pinned, DateTime Created, DateTime Updated, bool OnDesktop);

    public sealed record PlanView(string Revision, string Pc, List<TaskList> Lists, List<TaskItem> Tasks, List<PhoneNote> Notes, List<CalEvent> Events);

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>The plan as the phone sees it; the revision is a hash of it, so it only changes when something the phone shows does.</summary>
    public static PlanView Build(PlanData d, string pc)
    {
        var notes = d.Notes.Select(n => new PhoneNote(n.Id, n.Text, n.Color, n.Pinned, n.Created, n.Updated, n.OnDesktop)).ToList();
        var body = new PlanView("", pc, d.Lists, d.Tasks, notes, d.Events);
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body, Json));
        return body with { Revision = Convert.ToHexString(hash)[..16].ToLowerInvariant() };
    }

    /// <summary>
    /// One change from the phone. Every kind can be sent twice without harm (the phone sends again when an answer got lost):
    /// put = add or replace by id, delete = remove when there, done = set to that state, skip = leave one time of a repeating event out.
    /// A repeating task ticked off gets its next copy with NextId (the id the phone already shows it under).
    /// </summary>
    public sealed record Change([property: System.Text.Json.Serialization.JsonPropertyName("op")] string Kind, TaskItem? Task = null, PhoneNote? Note = null, CalEvent? Event = null, TaskList? List = null,
                            string? Id = null, bool? Done = null, DateTime? Start = null, string? NextId = null);

    public sealed record Changes(List<Change>? Ops);

    /// <summary>Applies the phone's changes to the plan (call inside Plan.Change, on the window's thread). Returns how many were used.</summary>
    public static int Apply(PlanData d, IEnumerable<Change> ops)
    {
        var used = 0;
        foreach (var op in ops)
        {
            switch (op.Kind)
            {
                case "putTask" when op.Task is { Id.Length: > 0 } t:
                    if (d.Lists.All(l => l.Id != t.ListId)) t.ListId = d.Lists[0].Id;
                    t.Title = t.Title.Trim().Length > 0 ? t.Title.Trim() : "Untitled task";
                    if (d.Tasks.FirstOrDefault(x => x.Id == t.Id) is { } old)
                    {
                        var wasDone = old.Done;
                        old.Title = t.Title;
                        old.Notes = t.Notes ?? "";
                        old.ListId = t.ListId;
                        old.Due = t.Due;
                        old.RemindAt = t.RemindAt;
                        old.Repeat = t.Repeat;
                        old.Important = t.Important;
                        old.Steps = t.Steps ?? [];
                        if (t.Done != wasDone) SetDone(d, old, t.Done, op.NextId);
                    }
                    else
                    {
                        var done = t.Done;
                        t.Done = false;
                        t.DoneAt = null;
                        t.Notes ??= "";
                        t.Steps ??= [];
                        d.Tasks.Add(t);
                        if (done) SetDone(d, t, true, op.NextId);
                    }
                    used++;
                    break;
                case "doneTask" when op.Id is { } id && op.Done is { } doneNow:
                    if (d.Tasks.FirstOrDefault(x => x.Id == id) is { } task && task.Done != doneNow) SetDone(d, task, doneNow, op.NextId);
                    used++;
                    break;
                case "deleteTask" when op.Id is { } id:
                    d.Tasks.RemoveAll(x => x.Id == id);
                    used++;
                    break;
                case "putNote" when op.Note is { Id.Length: > 0 } n:
                    if (d.Notes.FirstOrDefault(x => x.Id == n.Id) is { } note)
                    {
                        // the phone never moves the sticky: its place on the desktop stays
                        note.Text = n.Text ?? "";
                        note.Color = Palette.Valid(n.Color) ? n.Color : note.Color;
                        note.Pinned = n.Pinned;
                        note.Updated = n.Updated == default ? DateTime.Now : n.Updated;
                    }
                    else
                        d.Notes.Add(new Note
                        {
                            Id = n.Id, Text = n.Text ?? "", Color = Palette.Valid(n.Color) ? n.Color : "Yellow", Pinned = n.Pinned,
                            Created = n.Created == default ? DateTime.Now : n.Created, Updated = n.Updated == default ? DateTime.Now : n.Updated
                        });
                    used++;
                    break;
                case "deleteNote" when op.Id is { } id:
                    foreach (var deleted in d.Notes.Where(x => x.Id == id).ToList())
                    {
                        d.Notes.Remove(deleted);
                        NotePictures.Forget(deleted);
                    }
                    used++;
                    break;
                case "putEvent" when op.Event is { Id.Length: > 0 } e:
                    if (e.End < e.Start) e.End = e.Start;
                    e.Title = e.Title.Trim().Length > 0 ? e.Title.Trim() : "(No title)";
                    e.Skip ??= [];
                    e.Location ??= "";
                    e.Notes ??= "";
                    if (!Palette.Names.Contains(e.Color)) e.Color = "Purple";
                    var i = d.Events.FindIndex(x => x.Id == e.Id);
                    if (i >= 0)
                    {
                        // an imported event keeps its calendar id, so importing the file again still finds it
                        e.Uid = d.Events[i].Uid;
                        e.ReplacesStart = d.Events[i].ReplacesStart;
                        d.Events[i] = e;
                    }
                    else d.Events.Add(e);   // with the calendar id a phone import gave it, so importing again updates it
                    used++;
                    break;
                case "deleteEvent" when op.Id is { } id:
                    if (d.Events.FirstOrDefault(x => x.Id == id) is { } gone)
                    {
                        d.Events.Remove(gone);
                        if (gone.Uid is { } uid && gone.ReplacesStart is null) d.Events.RemoveAll(x => x.Uid == uid && x.ReplacesStart is not null);
                    }
                    used++;
                    break;
                case "skipEvent" when op.Id is { } id && op.Start is { } start:
                    if (d.Events.FirstOrDefault(x => x.Id == id) is { } series && !series.Skip.Contains(start)) series.Skip.Add(start);
                    used++;
                    break;
                case "putList" when op.List is { Id.Length: > 0 } l:
                    if (d.Lists.FirstOrDefault(x => x.Id == l.Id) is { } list) list.Name = l.Name.Trim().Length > 0 ? l.Name.Trim() : list.Name;
                    else d.Lists.Add(new TaskList { Id = l.Id, Name = l.Name.Trim().Length > 0 ? l.Name.Trim() : "List" });
                    used++;
                    break;
            }
        }
        return used;
    }

    private static void SetDone(PlanData d, TaskItem task, bool done, string? nextId) => Services.Plan.Tick(d, task, done, nextId);
}
