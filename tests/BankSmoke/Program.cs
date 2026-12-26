// Question bank: reading files, finding questions, close answers, random
// selection and the most missed questions.
//
//   dotnet run -c Release --project tests/BankSmoke
//   dotnet run -c Release --project tests/BankSmoke -- file.pdf     (shows what is found)
//   dotnet run -c Release --project tests/BankSmoke -- --sql "<connection string>"
using System.ComponentModel.DataAnnotations;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using ClassBridge.Services.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

Console.OutputEncoding = Encoding.UTF8;

if (args.Length == 1)
{
    var read = BankFileReader.Read(new BankFileRequest
        { FileName = args[0], Content = File.ReadAllBytes(args[0]) });
    Console.WriteLine(read.Text);
    foreach (var found in QuestionTextParser.Parse(read.Text).Questions)
        Console.WriteLine($"[{found.Request.Type}] {found.Request.Text} => {found.Request.ModelAnswer}" +
            string.Join(" | ", found.Request.Options.Select(o => (o.IsCorrect ? "*" : "") + o.Text)) + " " + found.Problem);
    return;
}

var failures = 0;
var passes = 0;
void Check(bool valid, string name)
{
    if (valid) passes++; else failures++;
    if (!valid) Console.WriteLine("FAIL " + name);
}
async Task Refused<T>(Func<Task> action, string name) where T : Exception
{
    try { await action(); } catch (T) { Check(true, name); return; }
    Check(false, name);
}
List<QuestionTextParser.Parsed> Parse(string text) => QuestionTextParser.Parse(text).Questions;
string Right(SaveQuestionRequest q) => string.Join("|", q.Options.Where(o => o.IsCorrect).Select(o => o.Text));

// ---- finding questions in text ----
var worksheet = Parse("""
    Water cycle worksheet
    Answer all questions

    1. What is the capital of Egypt?
    A) Alexandria
    B) Cairo
    C) Aswan
    Answer: B

    2) Which are rivers? (3 points)
    a. Nile
    b. Sahara
    c. Amazon
    Answer: A and C

    Q3: The Nile flows north.
    Answer: True
    4- The capital of France is ____.
    Ans: Paris
    5. Explain how clouds form when warm wet air rises high above the
    ground.
    Model answer: Water vapour rises, cools and condenses.
    6. Name the stages.
    Answer:
    1. Evaporation
    2. Condensation
    7. A question nobody answered?
    8. Pick one  A) red  B) *blue  C) green
    9. Is ice lighter than water?
    A) Yes
    B) No (correct)
    10. Broken choice
    A) x
    B) y
    """);
Check(worksheet.Count == 10, $"Ten questions ({worksheet.Count})");
Check(worksheet[0].Request is { Type: QuestionType.SingleChoice, Options.Count: 3 } && Right(worksheet[0].Request) == "Cairo", "Single choice");
Check(worksheet[1].Request is { Type: QuestionType.MultipleChoice, Points: 3, Text: "Which are rivers?" } && Right(worksheet[1].Request) == "Nile|Amazon", "Multiple choice and points");
Check(worksheet[2].Request.Type == QuestionType.TrueFalse && Right(worksheet[2].Request) == "True", "True or false");
Check(worksheet[3].Request.Type == QuestionType.FillBlank && Right(worksheet[3].Request) == "Paris", "Fill in the blank");
Check(worksheet[4].Request.Text.EndsWith("above the ground.") && worksheet[4].Request.ModelAnswer!.StartsWith("Water vapour"), "Wrapped line joined");
Check(worksheet[5].Request.ModelAnswer == "Evaporation\nCondensation", "Numbered list as an answer: " + worksheet[5].Request.ModelAnswer);
Check(worksheet[6] is { HasAnswer: false, Problem: null }, "Question without an answer kept");
Check(worksheet[7].Request.Options.Count == 3 && Right(worksheet[7].Request) == "blue", "Choices on one line: " + Right(worksheet[7].Request));
Check(Right(worksheet[8].Request) == "No", "Marked correct choice");
Check(worksheet[9].Problem is not null, "Choices without an answer reported");
Check(QuestionTextParser.Parse("Title\n1. A?\nAnswer: b").Note is not null, "Left out title reported");

var arabic = Parse("""
    س1: ما هي عاصمة مصر؟
    أ) الإسكندرية
    ب) القاهرة
    الإجابة: ب
    ٢- اشرح دورة الماء.
    الإجابة النموذجية: يتبخر الماء ثم يتكثف ثم يسقط المطر
    ٣. النيل يجري شمالا
    الاجابة: صح
    """);
Check(arabic.Count == 3 && Right(arabic[0].Request) == "القاهرة", "Arabic choices");
Check(arabic[1].Request.ModelAnswer == "يتبخر الماء ثم يتكثف ثم يسقط المطر", "Arabic model answer");
Check(Right(arabic[2].Request) == "True", "Arabic true or false");

// "س" asks and "ج" answers.
var short1 = Parse("""
    اختبار العلوم

    س: ما هي عاصمة مصر؟
    ج: القاهرة
    س/ ما الكوكب الأحمر؟
    ج/ المريخ
    س١: أي مما يلي من الثدييات؟
    أ) الحوت
    ب) القرش
    ج) التمساح
    ج: أ
    س ٢: الشمس تشرق من الغرب
    ج: خطأ
    س 3 - ما ناتج ٥ × ٦ ؟ ج: ٣٠
    س: عاصمة فرنسا هي ______
    ج: باريس
    السؤال الأول: ما وحدة قياس القوة؟

    ج: النيوتن
    س) اختر كل الأعداد الزوجية
    أ) ٢
    ب) ٣
    ج) ٤
    ج: أ، ج
    س: ما قيمة س إذا كان س - ٣ = ٠ ؟
    ج: س = ٣
    س. اذكر حالات المادة
    ج:
    ١- صلبة
    ٢- سائلة
    """);
Check(short1.Count == 10, $"س/ج: ten questions ({short1.Count})");
Check(short1.All(q => q is { HasAnswer: true, Problem: null }), "س/ج: every question has its answer");
Check(short1[0].Request is { Text: "ما هي عاصمة مصر؟", ModelAnswer: "القاهرة" }, "س: and ج:");
Check(short1[1].Request.ModelAnswer == "المريخ", "س/ and ج/");
Check(Right(short1[2].Request) == "الحوت" && short1[2].Request.Options.Count == 3, "ج) is a choice, ج: the answer");
Check(Right(short1[3].Request) == "False", "Arabic false");
Check(short1[4].Request is { Text: "ما ناتج 5 × 6 ؟", ModelAnswer: "30" }, "Question and answer on one line");
Check(short1[5].Request.Type == QuestionType.FillBlank && Right(short1[5].Request) == "باريس", "Arabic blank");
Check(short1[6].Request is { Text: "ما وحدة قياس القوة؟", ModelAnswer: "النيوتن" }, "Numbered in words, empty line before ج");
Check(Right(short1[7].Request) == "2|4", "Two correct Arabic choices");
Check(short1[8].Request.ModelAnswer == "س = 3", "س inside maths is not a new question");
Check(short1[9].Request.ModelAnswer == "1- صلبة\n2- سائلة", "List as an answer under ج:");

var short2 = Parse("""
    سؤال 1: اختر الإجابة
    أ- أحمر
    ب- أزرق
    ج: ب
    س2) كم عدد القارات؟
    ج2) سبعة
    س:
    ما أطول نهر في العالم؟
    جـ: النيل
    س: اختر العاصمة
    أ) طنطا
    ب) القاهرة
    ج: ب
    س: اختر اللون
    أ- أحمر
    ب- أخضر
    ج- أزرق
    جواب: ج
    ‏س: هل الماء سائل؟‏
    ‏ج: (صح)
    """);
Check(short2.Count == 6 && short2.All(q => q is { HasAnswer: true, Problem: null }), $"س/ج: second set ({short2.Count})");
Check(Right(short2[0].Request) == "أزرق" && short2[0].Request.Options.Count == 2, "ج: ب under two dashed choices is the answer");
Check(short2[1].Request is { Text: "كم عدد القارات؟", ModelAnswer: "سبعة" }, "س2) and ج2)");
Check(short2[2].Request is { Text: "ما أطول نهر في العالم؟", ModelAnswer: "النيل" }, "س alone on its line, جـ");
Check(Right(short2[3].Request) == "القاهرة", "Two choices then ج: letter");
Check(Right(short2[4].Request) == "أزرق" && short2[4].Request.Options.Count == 3, "ج- is the third choice");
Check(Right(short2[5].Request) == "True", "Invisible direction marks, (صح)");

var shortKey = Parse("س1: ما أكبر كوكب؟\nس2: ما أصغر كوكب؟\n\nالإجابات\nج1: المشتري\nج2: عطارد");
Check(shortKey.Count == 2 && shortKey[0].Request.ModelAnswer == "المشتري" && shortKey[1].Request.ModelAnswer == "عطارد", "ج answers at the end");
Check(Parse("1. اختر\nأ) س\nب) ص\nج) ع\nالإجابة: ج") is [{ Request.Options.Count: 3 } third] && Right(third.Request) == "ع", "Choice ج without س marks");

var key = Parse("1. First?\n2. Second?\nA) x\nB) y\n\nAnswers\n1. One\n2. B");
Check(key.Count == 2 && key[0].Request.ModelAnswer == "One" && Right(key[1].Request) == "y", "Answer key at the end");

var plain = Parse("What is osmosis?\nAnswer: Water moving through a membrane\nWhat is diffusion?\nAnswer: Particles spreading out\n\nDefine a cell.\nAnswer: The unit of life");
Check(plain.Count == 3 && plain[2].Request.Text == "Define a cell.", "Questions without numbers");
Check(Parse("1. Water boils at 100.5 degrees in 1998?\nAnswer: 1.5 litres\n2. Next?").Count == 2, "Numbers inside the text");

// ---- answers close to the model answer ----
bool Close(string answer, string term, string question = "") => AnswerMatcher.Matches(answer, term, question);
const string clouds = "Water vapour rises, cools and condenses into tiny drops";
Check(Close("the water vapour rises then it cools and condenses to drops", clouds), "Same idea in other words");
Check(Close("WATER VAPOUR RISES, COOLS AND CONDENSES INTO TINY DROPS.", clouds), "Case and punctuation");
Check(Close("Vapour condensed in tiny drops after rising and cooling, from water", clouds), "Word endings");
Check(!Close("Water falls as rain", clouds), "Different answer");
Check(!Close("", clouds) && !Close("no idea", clouds), "Empty or no idea");
Check(!Close("Water vapour does not rise, cool or condense into tiny drops", clouds), "Opposite answer");
Check(Close("Paris", "The capital of France is Paris", "What is the capital of France?"), "Words of the question not needed");
Check(!Close("The capital of France", "The capital of France is Paris", "What is the capital of France?"), "Repeating the question is not an answer");
Check(!Close("It boils at 90 degrees celsius", "It boils at 100 degrees celsius"), "Wrong number");
Check(Close("it is osmosis", "osmosis") && !Close("osmotic", "osmosis") && !Close("mitosis", "meiosis"), "Different words stay different");

// Spelling mistakes.
Check(Close("it is osmosys", "osmosis") && Close("by evaportaion", "evaporation") && Close("photosinthesis", "photosynthesis"), "One or two wrong letters");
Check(Close("the proccess of osmosis", "process") && Close("the proces of osmosis", "process"), "Doubled or missing letter");
Check(!Close("the procces of osmosis", "process"), "Two mistakes in a short word are too many");
Check(Close("alkene", "alkane") && !Close("alkene", "\"alkane\"") && Close("an alkane", "\"alkane\""), "Quotes make a word exact");
Check(!Close("bell", "cell") && !Close("cat", "car") && !Close("16", "15"), "First letter, short words and numbers stay exact");
Check(Close("water vapor rises, cols and condenses into tiny drops", clouds), "Typos in a sentence");
Check(Close("البناء الضؤئي", "البناء الضوئي") && Close("عملية التبخير", "التبخر"), "Arabic spelling mistakes");
Check(!Close("cycle of watr", "water cycle"), "Typos keep the word order");

// The two cases from the teacher's screenshot.
const string x = "ما قيمة س إذا كان س - 3 = 0 ؟";
Check(Close("3", "س = 3", x) && Close("س=3", "س = 3", x) && Close("س - 3 = 0 إذن س = ٣", "س = 3", x), "x = 3 answered as 3");
Check(!Close("35", "س = 3", x) && !Close("س = 35", "س = 3", x) && !Close("-3", "س = 3", x) && !Close("", "س = 3", x), "Wrong values for x = 3");
Check(Close("x = -2.5", "x = -2.5") && !Close("2.5", "x = -2.5"), "Negative values");
var states = AnswerMatcher.TermsOf(AnswerMatcher.WithInclude("1- صلبة\n2- سائلة\n3- غازية", 4000));
Check(states.SequenceEqual(new[] { "صلبة", "سائلة", "غازية" }), "List numbers left out of includes: " + string.Join("|", states));
Check(AnswerMatcher.TermsOf("include: 1- صلبة\ninclude: 2) سائلة\ninclude: 1.5 litres").SequenceEqual(new[] { "صلبة", "سائلة", "1.5 litres" }), "List numbers in saved includes");
Check(Mark(1, "include: 1- صلبة\ninclude: 2- سائلة\ninclude: 3- غازية", "صلب و سائل و غاز") == 1, "صلب و سائل و غاز gets full marks");
Check(Mark(1, "include: 1- صلبة\ninclude: 2- سائلة\ninclude: 3- غازية", "صلب وسائل") == 0.66m, "Two of three states");
const string cycleAnswer = "تتبخر ثم تتكثف على شكل سحب ثم تمطر";
Check(Close(cycleAnswer, "يتبخر") && Close(cycleAnswer, "يتكثف") && Close(cycleAnswer, "مطر"), "Arabic verb forms: تتبخر for يتبخر, تمطر for مطر");
Check(Mark(1, "include: يتبخر\ninclude: مطر\ninclude: يتكثف", cycleAnswer) == 1, "The water cycle answer gets full marks");
Check(Close("نتبخر", "يتبخر") && Close("أتبخر", "يتبخر") && Close("التبخر", "يتبخر"), "Other persons and the noun");
Check(!Close("تمر", "مطر") && !Close("يكتب", "يتبخر") && !Close("تسقط", "يتكثف"), "Different Arabic words stay different");
Check(Close("الطاقات المتجددة", "الطاقة المتجددة") && !Close("غزال", "غازية"), "Arabic word endings");
Check(!Close("15", "5") && Close("it is 5 cm", "5") && !Close("I know", "no") && !Close("text", "x"), "Short answers are whole words");
Check(!Close("cycle of water", "water cycle"), "Two words stay as written");
Check(!Close("velocity is x < 5 metres", "velocity is x > 5 metres"), "Signs are not ignored");
Check(Close("الماء يتبخر ويتكثف ثم يسقط المطر", "يتبخر الماء ثم يتكثف ثم يسقط المطر"), "Arabic close answer");
Check(!Close("الماء لا يتبخر ثم يتكثف ثم يسقط المطر", "يتبخر الماء ثم يتكثف ثم يسقط المطر"), "Arabic opposite answer");
Check(AnswerMatcher.WithInclude("One\nTwo", 4000) == "One\nTwo\ninclude: One\ninclude: Two", "Include lines added");

// A share of the points for each include found.
decimal? Mark(decimal points, string model, string answer) => AttemptReviewService.AutoScoreWritten(
    new QuizQuestion { Type = QuestionType.Written, Text = "Explain.", Points = points, ModelAnswer = model },
    new QuizAnswerData { Text = answer });
Check(Mark(2, "include: evaporation\ninclude: condensation", "evaporation and condensation") == 2, "Both includes: full marks");
Check(Mark(2, "include: evaporation\ninclude: condensation", "only evaporaton") == 1, "One of two includes: half: " + Mark(2, "include: evaporation\ninclude: condensation", "only evaporaton"));
Check(Mark(2, "include: evaporation\ninclude: condensation", "rain") == 0, "No include found: zero");
Check(Mark(1, "include: solid\ninclude: liquid\ninclude: gas", "solid") == 0.33m, "A third of a point, not rounded up");
Check(Mark(1, "Model answer only", "anything") is null, "No includes: the teacher marks it");

// Marking modes, on an attempt with a written question without includes.
QuizAttempt Closed(QuizMarking marking, string model, string answer)
{
    var question = new QuizQuestion { Id = 1, Type = QuestionType.Written, Text = "Name the states.", Points = 3, ModelAnswer = model };
    var attempt = new QuizAttempt { Status = AttemptStatus.InProgress, MaxScore = 3 };
    attempt.Answers.Add(new QuizAttemptAnswer { QuestionId = 1,
        AnswerJson = JsonSerializer.Serialize(new QuizAnswerData { Text = answer }, JsonSerializerOptions.Web) });
    StudentWorkService.CloseAttempt(attempt, [question], DateTime.UtcNow, DateTime.UtcNow, marking);
    return attempt;
}
const string statesModel = "1- صلبة\n2- سائلة\n3- غازية";
Check(Closed(QuizMarking.Teacher, statesModel, "صلب") is { Status: AttemptStatus.AwaitingMarking, PublishedAtUtc: null }, "Teacher marking: no includes waits");
Check(Closed(QuizMarking.AutoAtClose, statesModel, "صلب و سائل") is { Status: AttemptStatus.Graded, Score: 2, PublishedAtUtc: null }, "Automatic: model answer lines, published at close");
Check(Closed(QuizMarking.AutoOnSubmit, statesModel, "صلب و سائل و غاز") is { Status: AttemptStatus.Graded, Score: 3, PublishedAtUtc: not null }, "Automatic: published on submit");
Check(Closed(QuizMarking.AutoOnSubmit, "", "anything") is { Status: AttemptStatus.Graded, Score: 0 }, "Automatic: nothing to compare gets zero");

// Re-marking submitted attempts with the current rules.
QuizAttempt Old(params (int Question, string Text, decimal? Points)[] answers)
{
    var attempt = new QuizAttempt { Status = AttemptStatus.Graded, MaxScore = 3, Score = answers.Sum(a => a.Points ?? 0) };
    foreach (var (question, text, points) in answers)
        attempt.Answers.Add(new QuizAttemptAnswer { QuestionId = question, PointsAwarded = points,
            AnswerJson = JsonSerializer.Serialize(new QuizAnswerData { Text = text }, JsonSerializerOptions.Web) });
    return attempt;
}
var cycle = new QuizQuestion { Id = 1, Type = QuestionType.Written, Text = "اشرح دورة الماء", Points = 1, ModelAnswer = "include: يتبخر\ninclude: مطر\ninclude: يتكثف" };
var essay = new QuizQuestion { Id = 2, Type = QuestionType.Written, Text = "Discuss.", Points = 2, ModelAnswer = "Any good essay" };
var graded = Old((1, cycleAnswer, 0m), (2, "my essay", 1.5m));
Check(QuizRemarkService.Remark(graded, [cycle, essay], QuizMarking.Teacher, DateTime.UtcNow) && graded.Score == 2.5m && graded.Status == AttemptStatus.Graded,
    "Re-mark raises the include question and keeps the teacher's essay mark: " + graded.Score);
Check(!QuizRemarkService.Remark(graded, [cycle, essay], QuizMarking.Teacher, DateTime.UtcNow), "Re-marking again changes nothing");
var waitingAttempt = Old((1, cycleAnswer, 0m), (2, "my essay", null));
waitingAttempt.Status = AttemptStatus.AwaitingMarking; waitingAttempt.Score = null;
QuizRemarkService.Remark(waitingAttempt, [cycle, essay], QuizMarking.Teacher, DateTime.UtcNow);
Check(waitingAttempt is { Status: AttemptStatus.AwaitingMarking, Score: null } && waitingAttempt.Answers[0].PointsAwarded == 1, "An unmarked essay keeps the attempt waiting");
QuizRemarkService.Remark(waitingAttempt, [cycle, essay], QuizMarking.AutoOnSubmit, DateTime.UtcNow);
Check(waitingAttempt is { Status: AttemptStatus.Graded, PublishedAtUtc: not null }, "On an automatic quiz the essay is marked too, and published");

// The editor's include fields: split from the answer and put back.
var split = IncludeLines.Split("Plants use light.\r\nINCLUDE: *sunlight*\r\ninclude: food\r\ninclude:\r\nSecond line");
Check(split.Text == "Plants use light.\nSecond line" && split.Terms.SequenceEqual(new[] { "sunlight", "food" }), "Include lines split out");
var joined = IncludeLines.Join(split.Text, new[] { "sunlight", " include: water ", "", "sunlight" });
Check(joined == "Plants use light.\nSecond line\ninclude: sunlight\ninclude: water", "Include fields joined: " + joined);
Check(AnswerMatcher.TermsOf(joined).SequenceEqual(new[] { "sunlight", "water" }), "Joined lines are what marking reads");
Check(IncludeLines.Join("  ", new[] { " " }) is null && IncludeLines.Join(null, new[] { "cell" }) == "include: cell", "Includes without a model answer");
Check(IncludeLines.Split(null) is { Text: "", Terms.Count: 0 }, "No model answer");
Check(AnswerMatcher.WithInclude("Text\ninclude: word", 4000) == "Text\ninclude: word", "The teacher's own include lines kept");
Check(AnswerMatcher.WithInclude(new string('a', 3000), 4000)!.Length == 3000, "Too long stays for the teacher");
Check(AnswerMatcher.AsInclude("Paris", 1000) == "include: Paris" && AnswerMatcher.AsInclude("15", 1000) == "15", "Fill in the blank include");

// ---- include words picked from the model answer ----
const string picked = "1- Plants make food by photosynthesis, using light energy.\r\nThey release oxygen.";
var offered = AnswerWords.Of(picked);
Check(string.Join(' ', offered.Select(w => w.Text)) == "Plants make food by photosynthesis using light energy They release oxygen",
    "Words offered without list numbers or punctuation: " + string.Join(' ', offered.Select(w => w.Text)));
Check(offered[7].Line == 0 && offered[8].Line == 1, "Words know their line");
Check(AnswerWords.Stretch(picked, offered, "light", 7) == "light energy", "Phrase stretched forwards");
Check(AnswerWords.Stretch(picked, offered, "Energy", 4) == "photosynthesis, using light energy", "Phrase stretched backwards");
Check(AnswerWords.Stretch(picked, offered, "light energy", 6) == "light energy", "A word already inside changes nothing");
Check(AnswerWords.Stretch(picked, offered, "oxygen", 0) is null, "No phrase across lines");
Check(AnswerWords.Stretch(picked, offered, "chlorophyll", 0) is null, "No phrase from a word that is not there");
Check(AnswerMatcher.Matches("plants use light energy", AnswerWords.Stretch(picked, offered, "light", 7)!, null), "A picked phrase is marked");
Check(AnswerWords.Used(offered, ["Light Energy", "\"oxygen\""]).Order().SequenceEqual(new[] { 6, 7, 10 }), "Picked words shown as used");
var equation = AnswerWords.Of("x = -3 | س = 3");
Check(equation.Select(w => w.Text).SequenceEqual(new[] { "x", "-3", "س", "3" }) && equation[2].Line == 1, "Signs and accepted answers");
Check(AnswerWords.Stretch("x = -3 | س = 3", equation, "x", 1) == "x = -3", "An equation as a phrase");
Check(AnswerWords.Unquote("“alkane”") is ("alkane", true) && AnswerWords.Unquote("alkane") is ("alkane", false), "Exact terms read");
var exactTerm = AnswerWords.Quote("alkane", true);
Check(!AnswerMatcher.Matches("alkene", exactTerm, null) && AnswerMatcher.Matches("an alkane gas", exactTerm, null), "Exact terms marked exactly");
Check(AnswerMatcher.TermsOf(IncludeLines.Join("It is an alkane.", [exactTerm])).SequenceEqual(new[] { exactTerm }), "Exact terms saved");

// ---- ebook answers with include words ----
decimal? Ebook(EbookFieldKind kind, string key, string answer, decimal points = 2) =>
    ClassBridge.Services.Ebooks.EbookService.AutoScore(
        new EbookField { Kind = kind, AnswerKey = key, Points = points }, answer);
Check(Ebook(EbookFieldKind.Blank, "Cairo|القاهرة", "cairo") == 2 && Ebook(EbookFieldKind.Blank, "Cairo|القاهرة", "Ciaro") == 2, "Blank: accepted answer with a typo");
Check(Ebook(EbookFieldKind.Blank, "Cairo", "Giza") == 0, "Blank: wrong answer");
Check(Ebook(EbookFieldKind.Blank, "include: sunlight\ninclude: water", "plants need water and sun light to live, sunlite too") == 2, "Blank: includes found in a long answer");
Check(Ebook(EbookFieldKind.Blank, "include: sunlight\ninclude: 100", "sunlight only") == 1, "Blank: one include of two is half");
Check(Ebook(EbookFieldKind.Blank, "include: 100", "it boils at 1000") == 0, "Blank: numbers stay exact");
Check(Ebook(EbookFieldKind.Written, "Plants make food.", "anything") == 0, "Written without includes: unrelated answer gets no word marks (the AI judges it)");
Check(Ebook(EbookFieldKind.Written, "Plants make food.", "plants make the food") == 2, "Written without includes: close to the model answer");
Check(Ebook(EbookFieldKind.Written, "الف باء تاء", "الف باء تاء") == 2, "Written: Arabic model answer");
Check(Ebook(EbookFieldKind.Written, "Model\ninclude: الماء\ninclude: الشمس\ninclude: ثاني أكسيد الكربون", "يحتاج النبات الى الماء وضوء الشمس", 3) == 2, "Written: share of the points");
Check(Ebook(EbookFieldKind.Written, "include: \"alkane\"", "alkene") == 0 && Ebook(EbookFieldKind.Written, "include: alkane", "alkene") == 2, "Written: quotes make it exact");
Check(Ebook(EbookFieldKind.Written, "include: osmosis", "") == 0, "Written: empty answer with includes is zero");

// ---- uploads in written answers ----
bool NeedsUpload(string text, double height = 0.08) =>
    ClassBridge.Services.Ebooks.EbookUploadAdvisor.Heuristic(new ClassBridge.Services.Ebooks.UploadCandidate("k", text, height));
Check(NeedsUpload("3. Calculate the force needed to accelerate a 5 kg mass at 2 m/s^2.") && NeedsUpload("Solve 2x + 3 = 11 and show your working"), "Upload: calculation questions");
Check(NeedsUpload("احسب سرعة الجسم بعد 5 ثوان") && NeedsUpload("أثبت أن المثلث قائم الزاوية"), "Upload: Arabic calculation and proof questions");
Check(!NeedsUpload("1. Define osmosis.") && !NeedsUpload("ما الفرق بين المبتدأ والخبر؟"), "Upload: definition questions stay text");
Check(NeedsUpload("Question 4", 0.3), "Upload: a tall answer space");
var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 };
Check(ClassBridge.Services.Ebooks.EbookService.SniffUpload(png) == "image/png" &&
      ClassBridge.Services.Ebooks.EbookService.SniffUpload(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }) == "image/jpeg" &&
      ClassBridge.Services.Ebooks.EbookService.SniffUpload("%PDF-1.7\n"u8) == "application/pdf", "Upload: type from the first bytes");
Check(ClassBridge.Services.Ai.NameMatch.Matches("sherif badawy", "شريف بدوي") &&
      ClassBridge.Services.Ai.NameMatch.Matches("sherif badawy", "شريف") &&
      ClassBridge.Services.Ai.NameMatch.Matches("شريف بدوي", "Sherif Badawi") &&
      ClassBridge.Services.Ai.NameMatch.Matches("Ahmed Hassan", "أحمد حسن") &&
      ClassBridge.Services.Ai.NameMatch.Matches("Mohamed Khaled", "محمد خالد") &&
      !ClassBridge.Services.Ai.NameMatch.Matches("sherif badawy", "أحمد حسن"), "Names: found in either script");
Check(ClassBridge.Services.Ebooks.EbookService.SniffUpload("<html><script>alert(1)</script>"u8) is null &&
      ClassBridge.Services.Ebooks.EbookService.SniffUpload("GIF89a"u8) is null, "Upload: html and other files refused");
Check(ClassBridge.Services.Ebooks.EbookQuestionText.IsArabicBackwards(new[]
      {
          new ClassBridge.Services.Ebooks.PageWord("ةلمجلا", 0.5, 0.1, 0.6, 0.12),
          new ClassBridge.Services.Ebooks.PageWord("ةفرعملا", 0.3, 0.1, 0.4, 0.12)
      }) &&
      !ClassBridge.Services.Ebooks.EbookQuestionText.IsArabicBackwards(new[]
      {
          new ClassBridge.Services.Ebooks.PageWord("الجملة", 0.5, 0.1, 0.6, 0.12)
      }), "Backwards Arabic page detected");

// ---- files ----
BankImportRequest ReadFile(string name, byte[] content) =>
    BankFileReader.Read(new BankFileRequest { FileName = name, Content = content });
byte[] Word(string body, string? numbering = null)
{
    const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
    using var stream = new MemoryStream();
    using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
    {
        void Part(string name, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(xml);
        }
        Part("word/document.xml", $"<w:document {ns}><w:body>{body}</w:body></w:document>");
        if (numbering is not null) Part("word/numbering.xml", $"<w:numbering {ns}>{numbering}</w:numbering>");
    }
    return stream.ToArray();
}
string Item(int level, string text) =>
    $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr><w:r><w:t>{text}</w:t></w:r></w:p>";
var word = ReadFile("q.docx", Word(
    Item(0, "Capital of Egypt?") + Item(1, "Aswan") + Item(1, "Cairo") + "<w:p><w:r><w:t xml:space=\"preserve\">Answer: </w:t></w:r><w:r><w:t>B</w:t></w:r></w:p>" +
    Item(0, "Pick a colour") + Item(1, "Red") + Item(1, "Blue") + "<w:p><w:r><w:t>Answer: A</w:t></w:r></w:p>",
    "<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:numFmt w:val=\"decimal\"/></w:lvl><w:lvl w:ilvl=\"1\"><w:numFmt w:val=\"lowerLetter\"/></w:lvl></w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>"));
var wordQuestions = Parse(word.Text);
Check(wordQuestions.Count == 2 && Right(wordQuestions[0].Request) == "Cairo" && Right(wordQuestions[1].Request) == "Red", "Word automatic numbering: " + word.Text);
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Check(ReadFile("a.txt", Encoding.GetEncoding(1256).GetBytes("ما هي العاصمة؟")).Text == "ما هي العاصمة؟", "Older Arabic text file");
Check(ReadFile("a.txt", Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("سؤال")).ToArray()).Text == "سؤال", "Unicode text file");
Check(ReadFile("a.CSV", "Type,Question"u8.ToArray()).IsTable, "CSV read as a table");
foreach (var (name, content) in new (string, byte[])[]
         { ("a.exe", [1, 2]), ("a.txt", []), ("a.txt", [0, 0, 1]), ("a.docx", "not a zip"u8.ToArray()), ("a.pdf", "%PDF-nope"u8.ToArray()) })
    await Refused<ValidationException>(() => Task.Run(() => ReadFile(name, content)), $"Refused {name} ({content.Length} bytes)");
Check(BankFileReader.ToReadingOrder("؟ﺲﯾرﺎﺑ ﻲھ ﺎﻣ .4".Select(c => c.ToString()).ToList()) == "4. ما هي باريس؟", "Arabic PDF order");

// ---- bank, quiz and graph ----
var services = new ServiceCollection();
var sql = args.Length == 2 && args[0] == "--sql" ? args[1] : null;
services.AddDbContextFactory<ApplicationDbContext>(o =>
    _ = sql is null ? o.UseInMemoryDatabase("bank") : o.UseSqlServer(sql));
await using var provider = services.BuildServiceProvider();
var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
await using var db = factory.CreateDbContext();

var run = Guid.NewGuid().ToString("N")[..8];
ClaimsPrincipal Account(string id, string role = "Teacher") => new(new ClaimsIdentity(
    [new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "Test"));
(Workspace, Lesson) School(string id)
{
    db.Users.Add(new ApplicationUser { Id = id, UserName = id, FullName = id });
    var workspace = new Workspace { Name = id, OwnerUserId = id };
    workspace.Members.Add(new WorkspaceMember { UserId = id, IsActive = true });
    var lesson = new Lesson { Workspace = workspace, Title = "Water cycle" };
    db.Add(lesson);
    return (workspace, lesson);
}
var (school, lesson) = School("bank-a-" + run);
var (_, otherLesson) = School("bank-b-" + run);
var empty = new Lesson { Workspace = school, Title = "Empty" };
db.Add(empty);
Quiz NewQuiz(string title) => new()
{
    Workspace = school, Title = title, PassingPercent = 50, DurationMinutes = 30,
    AvailableFromUtc = DateTime.UtcNow.AddDays(-1), AvailableUntilUtc = DateTime.UtcNow.AddDays(1), IsPublished = true
};
var quiz = NewQuiz("Quiz one");
var second = NewQuiz("Quiz two");
db.AddRange(quiz, second);
var students = Enumerable.Range(1, 3).Select(i => new Student
    { Workspace = school, FullName = $"Student {i}", StudentCode = $"{run}{i}" }).ToList();
db.AddRange(students);
await db.SaveChangesAsync();

var teacher = Account("bank-a-" + run);
var stranger = Account("bank-b-" + run);
var bank = new QuestionBankService(factory);
var import = new QuestionBankImportService(factory, bank);
var quizzes = new QuizQuestionService(factory);

var text = new BankImportRequest { Text = string.Join("\n", Enumerable.Range(1, 6).Select(i =>
    $"{i}. Describe stage {(char)('a' + i)}{(char)('a' + i)}\nAnswer: Vapour condenses making droplets number {i}")) };
var preview = await import.PreviewAsync(teacher, lesson.Id, text);
Check(preview is { ValidCount: 6, ErrorCount: 0 }, "Preview");
Check((await import.ImportAsync(teacher, lesson.Id, text))!.Imported == 6, "Import");
Check((await import.PreviewAsync(teacher, lesson.Id, text))!.DuplicateCount == 6, "Second import is all duplicates");
Check(await import.PreviewAsync(stranger, lesson.Id, text) is null, "Another teacher's lesson not found");
await Refused<UnauthorizedAccessException>(() => import.PreviewAsync(Account("x", "Student"), lesson.Id, text), "Students refused");

var items = (await bank.GetBankAsync(teacher, lesson.Id, null))!.Items;
Check(items.Select(i => i.Number).SequenceEqual([1, 2, 3, 4, 5, 6]), "Numbered from 1");
await bank.DeleteItemAsync(teacher, lesson.Id, items[5].Id);
var extra = await bank.CreateItemAsync(teacher, lesson.Id, new SaveQuestionRequest
    { Type = QuestionType.FillBlank, Text = "Capital of France ___", Options = [new() { Text = "Paris" }] });
Check(extra!.Number == 7, "A removed number is not used again");
if (sql is not null)
{
    await Task.WhenAll(Enumerable.Range(1, 5).Select(i => bank.CreateItemAsync(teacher, empty.Id,
        new SaveQuestionRequest { Type = QuestionType.Written, Text = $"Same moment {i}" })));
    Check((await bank.GetBankAsync(teacher, empty.Id, null))!.Items.Select(i => i.Number).SequenceEqual([1, 2, 3, 4, 5]), "Saved at the same moment, different numbers");
}

AddBankQuestionsRequest Pick(int count, int? id = null) => new() { LessonId = id ?? lesson.Id, Count = count };
var options = await quizzes.GetBankLessonsAsync(teacher, quiz.Id);
Check(options.Single(o => o.LessonId == lesson.Id).Available == 6 && options.All(o => o.LessonId != otherLesson.Id), "Lessons with questions");
var added = await quizzes.AddFromBankAsync(teacher, quiz.Id, Pick(4));
Check(added!.Questions.Count == 4 && added.Questions.Select(q => q.SortOrder).SequenceEqual([1, 2, 3, 4]), "Four added in order");
Check((await quizzes.GetBankLessonsAsync(teacher, quiz.Id)).Single(o => o.LessonId == lesson.Id).Available == 2, "Two left");
await Refused<ValidationException>(() => quizzes.AddFromBankAsync(teacher, quiz.Id, Pick(3)), "More than are left refused");
await Refused<ValidationException>(() => quizzes.AddFromBankAsync(teacher, quiz.Id, Pick(0)), "Zero refused");
await Refused<ValidationException>(() => quizzes.AddFromBankAsync(teacher, quiz.Id, Pick(1, otherLesson.Id)), "Another teacher's lesson refused");
Check(await quizzes.AddFromBankAsync(stranger, quiz.Id, Pick(1)) is null, "Another teacher's quiz not found");
added = await quizzes.AddFromBankAsync(teacher, quiz.Id, Pick(2));
Check(added!.Questions.Select(q => q.Text).Distinct().Count() == 6, "No question twice");
var written = added.Questions.First(q => q.Type == QuestionType.Written);
Check(written.ModelAnswer!.Contains("\ninclude: Vapour condenses"), "Model answer with include");
Check(added.Questions.Single(q => q.Type == QuestionType.FillBlank).Options.Single().Text == "include: Paris", "Blank with include");
var orders = new HashSet<string>();
for (var i = 0; i < 12; i++)
{
    var sample = NewQuiz("Sample");
    db.Add(sample);
    await db.SaveChangesAsync();
    orders.Add(string.Join(",", (await quizzes.AddFromBankAsync(teacher, sample.Id, Pick(3)))!.Questions.Select(q => q.Text)));
}
Check(orders.Count > 1, "Different quizzes get different questions");
await quizzes.AddFromBankAsync(teacher, second.Id, Pick(6));

// Students answer: 1 right, 2 wrong, and one question nobody gets right.
async Task Answer(Quiz target, Student student, Func<QuizQuestion, string?> answer)
{
    await using var context = factory.CreateDbContext();
    var questions = await context.QuizQuestions.Include(q => q.Options).Where(q => q.QuizId == target.Id).ToListAsync();
    var attempt = new QuizAttempt { WorkspaceId = school.Id, QuizId = target.Id, StudentId = student.Id, AttemptNumber = 1,
        Status = AttemptStatus.InProgress, StartedAtUtc = DateTime.UtcNow, MaxScore = 6, PassingPercent = 50 };
    foreach (var question in questions)
        if (answer(question) is { } value)
            attempt.Answers.Add(new QuizAttemptAnswer { QuestionId = question.Id,
                AnswerJson = JsonSerializer.Serialize(new QuizAnswerData { Text = value }, JsonSerializerOptions.Web) });
    StudentWorkService.CloseAttempt(attempt, questions, DateTime.UtcNow, DateTime.UtcNow);
    context.Add(attempt);
    await context.SaveChangesAsync();
}
string Good(QuizQuestion q) => q.ModelAnswer?.Split('\n')[0] ?? "it is paris";
Check((await quizzes.GetMostMissedAsync(teacher, 5)).Count == 0, "No graph before attempts");
await Answer(quiz, students[0], Good);
await Answer(quiz, students[1], q => q.Type == QuestionType.FillBlank ? "London" : Good(q));
await Answer(quiz, students[2], q => q.Type == QuestionType.FillBlank ? null : "something else entirely");
await Answer(second, students[0], q => q.Type == QuestionType.FillBlank ? "Rome" : Good(q));
var attempts = await db.QuizAttempts.AsNoTracking().Where(a => a.WorkspaceId == school.Id).OrderBy(a => a.Id).ToListAsync();
Check(attempts[0] is { Status: AttemptStatus.Graded, Score: 6 }, "Close answers marked without the teacher");
Check(attempts[2] is { Status: AttemptStatus.Graded, Score: 0 }, "Answers with no include found get zero without the teacher");
var missed = await quizzes.GetMostMissedAsync(teacher, 10);
Check(missed.Count == 6 && missed[0] is { WrongCount: 3, AnswerCount: 4, QuizCount: 2, BankNumber: 7, LessonTitle: "Water cycle" },
    "Most missed question, over two quizzes, with its lesson: " + JsonSerializer.Serialize(missed));
Check((await quizzes.GetMostMissedAsync(stranger, 5)).Count == 0, "Another teacher sees nothing");
await Refused<ValidationException>(() => quizzes.AddFromBankAsync(teacher, quiz.Id, Pick(1)), "Locked after the first attempt");

// ---- assistants work on their own groups only ----
var helperId = "helper-" + run;
db.Users.Add(new ApplicationUser { Id = helperId, UserName = helperId, FullName = "Helper" });
Group NewGroup(string name) => new() { Workspace = school, Name = name, OwnerUserId = "bank-a-" + run, JoinToken = name + run };
var mine = NewGroup("Mine");
var theirs = NewGroup("Theirs");
db.AddRange(mine, theirs);
db.GroupMembers.Add(new GroupMember { Group = mine, UserId = helperId, Role = GroupRole.Assistant });
var mineQuiz = NewQuiz("Mine quiz");
mineQuiz.Group = mine;
var theirQuiz = NewQuiz("Their quiz");
theirQuiz.Group = theirs;
var mineLesson = new Lesson { Workspace = school, Group = mine, Title = "Mine lesson" };
var theirLesson = new Lesson { Workspace = school, Group = theirs, Title = "Their lesson" };
var theirWork = new Assignment { Workspace = school, Group = theirs, Title = "Their homework", DueAtUtc = DateTime.UtcNow.AddDays(3), MaxScore = 10 };
db.AddRange(mineQuiz, theirQuiz, mineLesson, theirLesson, theirWork);
await db.SaveChangesAsync();

var helper = Account(helperId, "Assistant");
var quizEdit = new QuizService(factory);
var listed = (await quizEdit.GetQuizzesAsync(helper, null, null)).Items.Select(q => q.Title).ToList();
Check(listed.SequenceEqual(["Mine quiz"]), "An assistant lists only their group's quizzes: " + string.Join(",", listed));
Check((await quizEdit.GetQuizzesAsync(teacher, null, null)).TotalCount >= 4, "The teacher still lists every quiz");
Check(await quizEdit.GetQuizAsync(helper, theirQuiz.Id) is null, "Another group's quiz is not found");
SaveQuizRequest QuizFor(int? group) => new() { Title = "New", GroupId = group, DurationMinutes = 20 };
Check((await quizEdit.CreateQuizAsync(helper, QuizFor(mine.Id))).GroupId == mine.Id, "An assistant creates a quiz for their group");
await Refused<ValidationException>(() => quizEdit.CreateQuizAsync(helper, QuizFor(theirs.Id)), "Not for another group");
await Refused<ValidationException>(() => quizEdit.CreateQuizAsync(helper, QuizFor(null)), "Not for the whole workspace");
await Refused<ValidationException>(() => quizEdit.UpdateQuizAsync(helper, mineQuiz.Id, QuizFor(theirs.Id)), "Cannot move a quiz to another group");
Check(await quizzes.GetQuestionsAsync(helper, mineQuiz.Id) is not null, "An assistant opens their quiz's questions");
await Refused<UnauthorizedAccessException>(() => quizzes.GetQuestionsAsync(helper, theirQuiz.Id), "Not another group's questions");
await Refused<UnauthorizedAccessException>(() => new QuizRemarkService(factory).RemarkAsync(helper, theirQuiz.Id, false), "Nor re-mark it");
Check(await new QuizRemarkService(factory).RemarkAsync(helper, mineQuiz.Id, false) is { Applied: false }, "An assistant checks their quiz's marks");
Check((await quizzes.GetBankLessonsAsync(helper, mineQuiz.Id)).All(l => l.GroupId == mine.Id), "Bank questions only from their groups' lessons");
Check(await bank.GetBankAsync(helper, mineLesson.Id, null) is not null, "An assistant opens their lesson's bank");
await Refused<UnauthorizedAccessException>(() => bank.GetBankAsync(helper, theirLesson.Id, null), "Not another group's bank");

var lessonsService = new LessonService(factory, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<LessonService>.Instance);
var priced = await lessonsService.CreateLessonAsync(helper, new SaveLessonRequest { GroupId = mine.Id, Title = "Paid extra", PriceEgp = 50 });
Check(priced.PriceEgp == 50, "An assistant creates a lesson and sets its price");
await Refused<ValidationException>(() => lessonsService.CreateLessonAsync(helper, new SaveLessonRequest { GroupId = theirs.Id, Title = "No" }), "Not in another group");
Check(await lessonsService.UpdateLessonAsync(helper, theirLesson.Id, new SaveLessonRequest { GroupId = theirs.Id, Title = "Changed" }) is null, "Nor edit its lessons");
Check((await lessonsService.GetLessonsAsync(helper, null, null)).Items.All(l => l.GroupId == mine.Id), "Lessons list: only their groups");

var homework = new AssignmentService(null!, factory);
var made = await homework.CreateAssignmentAsync(helper, new SaveAssignmentRequest { GroupId = mine.Id, Title = "Read", DueAtUtc = DateTime.UtcNow.AddDays(2) });
Check(made.GroupId == mine.Id, "An assistant creates homework for their group");
Check((await homework.GetAssignmentsAsync(helper, null)).Items.All(a => a.GroupId == mine.Id), "Homework list: only their groups");
Check(await homework.GetAssignmentAsync(helper, theirWork.Id) is null, "Another group's homework is not found");
await Refused<UnauthorizedAccessException>(() => new SubmissionService(factory, null!).GetSubmissionsAsync(helper, theirWork.Id), "Nor its submissions");
Check(await new SubmissionService(factory, null!).GetSubmissionsAsync(helper, made.Id) is not null, "An assistant reviews their homework's submissions");

db.Users.Add(new ApplicationUser { Id = "idle-" + run, UserName = "idle-" + run });
await db.SaveChangesAsync();
await Refused<UnauthorizedAccessException>(() => quizEdit.GetQuizzesAsync(Account("idle-" + run, "Assistant"), null, null), "An assistant of no group gets nothing");

// ---- the assistant: quiz shares and the student conduct filter ----
var plan = QuizPlan.Allocate(10, [new QuizPlan.Share(1, 20), new QuizPlan.Share(2, 30), new QuizPlan.Share(3, 50)]);
Check(plan.Select(s => s.Questions).SequenceEqual([2, 3, 5]), "Quiz plan: 20/30/50 of 10 questions");
var odd = QuizPlan.Allocate(10, [new QuizPlan.Share(1, 33.34m), new QuizPlan.Share(2, 33.33m), new QuizPlan.Share(3, 33.33m)]);
Check(odd.Sum(s => s.Questions) == 10, "Quiz plan: rounding still adds up to the total");
Assert(() => QuizPlan.Allocate(10, [new QuizPlan.Share(1, 20), new QuizPlan.Share(2, 30)]), "Quiz plan: shares must add up to 100");
Assert(() => QuizPlan.Allocate(10, [new QuizPlan.Share(1, 50), new QuizPlan.Share(1, 50)]), "Quiz plan: a lesson twice");
Assert(() => QuizPlan.Allocate(0, [new QuizPlan.Share(1, 100)]), "Quiz plan: needs questions");
void Assert(Action action, string name)
{
    try { action(); } catch (ValidationException) { Check(true, name); return; }
    Check(false, name);
}

Check(ClassBridge.Services.Ai.ConductFilter.Check("what homework is due on friday?") is null, "Conduct: a normal question passes");
Check(ClassBridge.Services.Ai.ConductFilter.Check("send me porn") == ClassBridge.Services.Ai.ConductFilter.Sexual, "Conduct: sexual request is caught");
Check(ClassBridge.Services.Ai.ConductFilter.Check("p0rnnnn pls") == ClassBridge.Services.Ai.ConductFilter.Sexual, "Conduct: disguised spelling is caught");
Check(ClassBridge.Services.Ai.ConductFilter.Check("you are a fuuuuck") == ClassBridge.Services.Ai.ConductFilter.Abusive, "Conduct: stretched swearing is caught");
Check(ClassBridge.Services.Ai.ConductFilter.Check("سكس") == ClassBridge.Services.Ai.ConductFilter.Sexual, "Conduct: Arabic is caught");
Check(ClassBridge.Services.Ai.ConductFilter.Check("my class in Essex, Bob and the Niger river, 3 assignments") is null, "Conduct: no false alarm on class, Essex, Bob, Niger");
Check(ClassBridge.Services.Ai.ConductFilter.Check("ما هي مرحلة الواجب القادم؟") is null, "Conduct: normal Arabic passes");
Check(ClassBridge.Services.Ai.ConductFilter.AsksForSolution("please solve my homework"), "Solve: English request");
Check(ClassBridge.Services.Ai.ConductFilter.AsksForSolution("give me the answers to the quiz"), "Solve: answers to the quiz");
Check(ClassBridge.Services.Ai.ConductFilter.AsksForSolution("حل الواجب"), "Solve: Arabic request");
Check(!ClassBridge.Services.Ai.ConductFilter.AsksForSolution("what homework do I have?"), "Solve: a plain reminder is allowed");
Check(!ClassBridge.Services.Ai.ConductFilter.AsksForSolution("when is my next quiz?"), "Solve: asking about a quiz is allowed");
Check(!ClassBridge.Services.Ai.ConductFilter.AsksForSolution("ما هو الواجب المطلوب؟"), "Solve: Arabic reminder is allowed");

Console.WriteLine($"{passes} passed, {failures} failed");
Environment.ExitCode = failures == 0 ? 0 : 1;
