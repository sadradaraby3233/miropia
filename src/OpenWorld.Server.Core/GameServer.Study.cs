using System.Globalization;
using System.Text.Json;

namespace OpenWorld.Server;

internal sealed record StudyPage(string Title, string Body);
internal sealed record StudyQuestion(string Prompt, string[] Choices, int Correct);
internal sealed record DegreeCourse(string Book, string Credit, WorkPlace Library, WorkPlace University, WorkPlace Hospital,
    StudyPage[] Pages, StudyQuestion[] Exam);

public sealed partial class GameServer
{
    private const string DiplomaKind = "eastgate_diploma";
    private DegreeCourse? _degree;
    private const int ReadingTicks = 4 * 60;

    private void LoadStudy()
    {
        _degree = null;
        string path = Path.Combine(_serverDir, "data", "foundations-of-anatomy.json");
        if (!File.Exists(path)) return;
        try
        {
            var c = JsonSerializer.Deserialize<DegreeCourse>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (c is null || !WorkText(c.Book, 80) || !WorkText(c.Credit, 300) || !ValidWorkPlace(c.Library) ||
                !ValidWorkPlace(c.University) || !ValidWorkPlace(c.Hospital) || Items.KindOf(DiplomaKind) is null ||
                c.Pages is not { Length: >= 2 and <= 12 } || !c.Pages.All(b => b is not null && WorkText(b.Title, 70) && WorkText(b.Body, 900)) ||
                c.Exam is not { Length: >= 3 and <= 20 } || !c.Exam.All(q => q is not null && WorkText(q.Prompt, 180) &&
                    q.Choices is { Length: >= 2 and <= 5 } && q.Choices.All(a => WorkText(a, 130)) && q.Correct >= 0 && q.Correct < q.Choices.Length))
            { Log.Add("study: invalid course, stations or diploma item"); return; }
            _degree = c;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("study: could not load the course: " + ex.Message); }
    }

    private void StudyMenu(ConnectedPlayer p, DegreeCourse c)
    {
        var j = p.Work;
        var entries = new List<WorkEntry>();
        string title = "Eastgate University. ";
        if (j.Credentialed)
        {
            title += "Your diploma is on file at Eastgate General. You can work as a doctor in this world.";
            entries.Add(new("Browse doctor cases", "doctor"));
        }
        else if (j.DiplomaHeld)
        {
            title += "You are carrying your diploma. Hand it in at hospital reception.";
            if (NearWork(p, c.Hospital)) entries.Add(new("Hand in your diploma", "study_file"));
            entries.Add(new("Directions to hospital reception", "study_hospital_guide"));
        }
        else if (j.ExamPassed)
        {
            title += "You passed. Go to the university registrar to collect your paper diploma.";
            if (NearWork(p, c.University)) entries.Add(new("Pick up your diploma", "study_diploma"));
            entries.Add(new("Directions to the university registrar", "study_registrar_guide"));
        }
        else if (!j.Trained || j.Shifts < 1)
            title += "Complete the mannequin induction and one paid hospital helper shift before enrolling.";
        else if (!j.BookBorrowed)
        {
            title += $"Go to the public library and check out {c.Book}.";
            if (NearWork(p, c.Library)) entries.Add(new("Check out the course book", "study_borrow"));
            entries.Add(new("Directions to the library lending desk", "study_library_guide"));
        }
        else if (j.PagesRead < c.Pages.Length)
        {
            title += $"{c.Book}. Pages read: {j.PagesRead} of {c.Pages.Length}.";
            entries.Add(new("Read the next page", "study_read"));
        }
        else
        {
            title += "Book finished. Pass every question before the registrar issues a diploma. You can review the book first.";
            entries.Add(new(j.ExamQuestion == 0 ? "Begin the exam" : "Continue the exam", "study_exam"));
        }
        if (j.BookBorrowed && j.PagesRead > 0) entries.Add(new("Review pages already read", "study_review"));
        entries.Add(new("Course sources and license", "study_credit"));
        entries.Add(new("Return to work journal", "menu"));
        SendWorkMenu(p, title, entries);
    }

    private void DoStudy(ConnectedPlayer p, string op, string id, string revision)
    {
        if (_degree is not { } c) { Notice(p, "This world does not offer the university course."); return; }
        var j = p.Work;
        switch (op)
        {
            case "study": StudyMenu(p, c); return;
            case "study_credit":
                SendWorkMenu(p, c.Credit, [new("Return to university", "study")]); return;
            case "study_library_guide": WorkGuide(p, c.Library); return;
            case "study_registrar_guide": WorkGuide(p, c.University); return;
            case "study_hospital_guide": WorkGuide(p, c.Hospital); return;
            case "study_review" when j.BookBorrowed:
                SendWorkMenu(p, "Pages you have finished", c.Pages.Take(j.PagesRead).Select((b, i) =>
                    new WorkEntry(b.Title, "study_review_page", i.ToString(CultureInfo.InvariantCulture)))
                    .Append(new("Return to university", "study")).ToList()); return;
            case "study_review_page" when j.BookBorrowed && int.TryParse(id, out int page) && page >= 0 && page < Math.Min(j.PagesRead, c.Pages.Length):
                SendWorkMenu(p, $"{c.Pages[page].Title}. {c.Pages[page].Body}", [new("Return to finished pages", "study_review")]); return;
            case "study_read" when j.BookBorrowed && j.PagesRead < c.Pages.Length:
                if (p.StudyPageIssued != j.PagesRead)
                { p.StudyPageIssued = j.PagesRead; p.StudyPageTick = _tick; }
                SendWorkMenu(p, $"Page {j.PagesRead + 1}. {c.Pages[j.PagesRead].Title}. {c.Pages[j.PagesRead].Body}",
                    [new("Mark this page read", "study_mark"), new("Listen to this page again", "study_read"), new("Close the book", "study")]); return;
            case "study_exam" when j.BookBorrowed && j.PagesRead >= c.Pages.Length && !j.ExamPassed && j.ExamQuestion < c.Exam.Length:
                p.StudyExamIssued = j.ExamQuestion;
                StudyQuestion q = c.Exam[j.ExamQuestion];
                SendWorkMenu(p, $"Exam question {j.ExamQuestion + 1} of {c.Exam.Length}. {q.Prompt}", q.Choices.Select((answer, i) =>
                    new WorkEntry(answer, "study_answer", i.ToString(CultureInfo.InvariantCulture))).Append(new("Pause the exam", "study")).ToList()); return;
        }
        if (revision != WorkRevision(p)) { Notice(p, "Your journal changed. Press J to reopen it."); return; }
        switch (op)
        {
            case "study_borrow" when j.Trained && j.Shifts > 0 && !j.BookBorrowed:
                if (CanDoWork(p, c.Library) && ApplyWork(p, j with { BookBorrowed = true }))
                    Notice(p, $"You check out {c.Book}. Open the university entry in J to start reading.");
                break;
            case "study_mark" when j.BookBorrowed && j.PagesRead < c.Pages.Length && p.StudyPageIssued == j.PagesRead:
                if (_tick - p.StudyPageTick < ReadingTicks) { Notice(p, "Give the page time to read out. You can reopen it from J."); break; }
                if (ApplyWork(p, j with { PagesRead = j.PagesRead + 1 }))
                { p.StudyPageIssued = -1; StudyMenu(p, c); }
                break;
            case "study_answer" when j.BookBorrowed && j.PagesRead >= c.Pages.Length && !j.ExamPassed &&
                    j.ExamQuestion < c.Exam.Length && p.StudyExamIssued == j.ExamQuestion && int.TryParse(id, out int choice) &&
                    choice >= 0 && choice < c.Exam[j.ExamQuestion].Choices.Length:
                bool correct = c.Exam[j.ExamQuestion].Correct == choice;
                bool passed = correct && j.ExamQuestion + 1 == c.Exam.Length;
                if (ApplyWork(p, j with { ExamQuestion = correct ? j.ExamQuestion + 1 : 0, ExamPassed = passed }))
                {
                    p.StudyExamIssued = -1;
                    Notice(p, passed ? "Exam passed. Walk to the university registrar to pick up the paper diploma." :
                        correct ? "Correct. Open the exam again for the next question." : "That answer was incorrect. Review the book, then try the exam again from question one.");
                }
                break;
            case "study_diploma" when j.ExamPassed && !j.DiplomaHeld && !j.Credentialed:
                if (!CanDoWork(p, c.University)) break;
                if (j.Active.Length > 0) { Notice(p, "Sign off your current assignment before collecting the diploma."); break; }
                if (p.RightHand.Length > 0 || HeldWorkSupply(p) is not null) { Notice(p, "Clear your right hand before taking the diploma."); break; }
                if (ApplyWork(p, j with { DiplomaHeld = true }))
                { SendHands(p); Notice(p, "The registrar hands you the paper diploma. Carry it to Eastgate General reception and hand it in."); }
                break;
            case "study_file" when j.DiplomaHeld && !j.Credentialed:
                FileDiploma(p, c); break;
            default: Notice(p, "That step is not available. Open the university entry in J to check your progress."); break;
        }
    }

    private void FileDiploma(ConnectedPlayer p, DegreeCourse c)
    {
        if (!CanDoWork(p, c.Hospital) || !ApplyWork(p, p.Work with { DiplomaHeld = false, Credentialed = true })) return;
        SendHands(p);
        Notice(p, "Reception checks and files your diploma. You are now qualified for doctor cases at Eastgate General. This is an in-game credential only.");
    }
}
