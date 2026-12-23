using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Application.Features.Sites;

/// <summary>
/// What each built-in template makes (SP-017). The purposes are the ones SharePoint offers templates for; the pages, texts and colours are
/// BlueSite's own. Content pages, lists and libraries come first, the home page last: it links to them by name.
/// </summary>
public static partial class BuiltInSiteTemplates
{
    private static JsonObject A(string verb, object props)
    {
        var o = JsonSerializer.SerializeToNode(props, SiteJson.Options)!.AsObject();
        o["verb"] = verb;
        return o;
    }

    /// <summary>A text in both languages.</summary>
    private static Dictionary<string, string> N(string en, string vi) => new() { ["en"] = en, ["vi"] = vi };

    private static readonly Dictionary<string, string> Files = N("Documents", "Tài liệu");

    private static JsonObject Folder(string en, string vi) => A("createFolder", new { names = N(en, vi) });
    private static JsonObject Library(string en, string vi) => A("createLibrary", new { names = N(en, vi) });
    private static JsonObject List(string en, string vi, ListTemplate template, bool nav = true) =>
        A("createList", new { titles = N(en, vi), template = template.ToString(), inNavigation = nav });
    private static JsonObject Theme(string name) => A("applyTheme", new { theme = name });
    private static JsonObject FilesLink() => A("addNavigationLink", new { titles = Files, target = "defaultLibrary" });
    private static JsonObject LibraryLink(string en, string vi) => A("addNavigationLink", new { titles = N(en, vi), target = "library", library = N(en, vi) });
    private static JsonObject Header(string layout, string color) => A("setHeader", new { layout, background = new { kind = "theme", themeColor = color } });
    private static JsonObject Footer() => A("setFooter", new { enabled = true, layout = "simple" });
    private static JsonObject FooterContents() => A("addNavigationLink", new { titles = N("Site contents", "Nội dung site"), target = "contents", area = "footer" });

    private static JsonObject Page(string en, string vi, params object[] sections) => A("createPage", new { titles = N(en, vi), sections, inNavigation = true });
    /// <summary>A page (news post) template: offered in "New page", not a page of the site.</summary>
    private static JsonObject PageTemplate(string en, string vi, params object[] sections) => A("createPage", new { titles = N(en, vi), sections, template = true });
    private static JsonObject Home(params object[] sections) => A("setHomePage", new { sections });

    // Sections
    private static object One(params object[] parts) => new { layout = "one", columns = new[] { parts } };
    private static object Soft(params object[] parts) => new { layout = "one", background = "soft", columns = new[] { parts } };
    private static object Wide(object part) => new { layout = "fullWidth", columns = new[] { new[] { part } } };
    /// <summary>The main column on the left, a narrow one on the right.</summary>
    private static object Main(object[] left, object[] right) => new { layout = "oneThirdRight", columns = new[] { left, right } };
    private static object Two(object[] left, object[] right) => new { layout = "two", columns = new[] { left, right } };
    private static object Three(object a, object b, object c) => new { layout = "three", columns = new[] { new[] { a }, [b], [c] } };

    // Web parts
    private static object Part(string type, object props) => new { type, props };
    private static object Html(string en, string vi) => Part("text", new { html = N(en, vi) });
    private static object Hero(params object[] items) => Part("hero", new { layout = "tiles", items });
    private static object Tile(string en, string vi, string descEn, string descVi, object link) => new { title = N(en, vi), description = N(descEn, descVi), link };
    private static object Banner(string en, string vi, string subEn, string subVi) =>
        Part("banner", new { title = N(en, vi), subtitle = N(subEn, subVi), background = "strong", alignment = "left" });
    private static object Links(string en, string vi, params object[] items) => Part("quickLinks", new { layout = "list", title = N(en, vi), items });
    private static object Link(string en, string vi, object url) => new { title = N(en, vi), url };
    private static object Link(string en, string vi, string descEn, string descVi, object url) => new { title = N(en, vi), description = N(descEn, descVi), url };
    private static object News(string en, string vi, string layout = "topStory", int count = 4) =>
        Part("news", new { source = "site", layout, count, showAddNews = true, title = N(en, vi) });
    private static object Events(string en, string vi, string layout = "cards") =>
        Part("events", new { source = "list", listId = Ref("$list", N(en, vi)), layout, count = 4, title = N(en, vi) });
    private static object Items(string en, string vi, int count = 10) => Part("list", new { listId = Ref("$list", N(en, vi)), title = N(en, vi), itemCount = count });
    private static object Docs() => Part("documentLibrary", new { libraryId = Ref("$library", "default"), title = Files, itemCount = 10 });
    private static object Docs(string en, string vi) => Part("documentLibrary", new { libraryId = Ref("$library", N(en, vi)), title = N(en, vi), itemCount = 10 });
    private static object People(string en, string vi) => Part("people", new { userIds = Ref("$owners", true), layout = "descriptive", title = N(en, vi) });
    private static object Countdown(string en, string vi, int days) => Part("countdown", new { target = Ref("$inDays", days), title = N(en, vi) });
    private static object Activity() => Part("siteActivity", new { count = 8, title = N("Site activity", "Hoạt động của site") });
    private static object Call(string en, string vi, string buttonEn, string buttonVi, object url) =>
        Part("callToAction", new { text = N(en, vi), buttonLabel = N(buttonEn, buttonVi), url, background = "soft", alignment = "center" });

    // References by name (SiteTemplatePages resolves them on the site)
    private static object Ref(string key, object value) => new Dictionary<string, object> { [key] = value };
    private static object PageUrl(string en, string vi) => Ref("$page", N(en, vi));
    private static object ListUrl(string en, string vi) => Ref("$listUrl", N(en, vi));
    private static object LibraryUrl(string en, string vi) => Ref("$libraryUrl", N(en, vi));
    private static object FilesUrl() => Ref("$libraryUrl", "default");
    private static object ContentsUrl() => Ref("$contents", true);

    /// <summary>Questions and answers, as headings (the table of contents web part lists them).</summary>
    private static object[] Faq(params (string En, string Vi, string AnswerEn, string AnswerVi)[] items) =>
    [
        Main(
            [Html(string.Concat(items.Select(i => $"<h2>{i.En}</h2><p>{i.AnswerEn}</p>")), string.Concat(items.Select(i => $"<h2>{i.Vi}</h2><p>{i.AnswerVi}</p>")))],
            [Part("toc", new { levels = 2, title = N("On this page", "Trên trang này") })]),
    ];

    private static readonly object StatusReport = One(Html(
        "<h2>Summary</h2><p>One or two sentences: are we on track?</p><h2>Done this period</h2><ul><li>…</li></ul><h2>Next</h2><ul><li>…</li></ul><h2>Risks and decisions needed</h2><ul><li>…</li></ul>",
        "<h2>Tóm tắt</h2><p>Một, hai câu: việc có đúng tiến độ không?</p><h2>Đã xong trong kỳ</h2><ul><li>…</li></ul><h2>Việc tiếp theo</h2><ul><li>…</li></ul><h2>Rủi ro và việc cần quyết định</h2><ul><li>…</li></ul>"));

    private static readonly object EventRecap = One(Html(
        "<h2>What happened</h2><p>The event in a few sentences.</p><h2>Highlights</h2><ul><li>…</li></ul><h2>In numbers</h2><p>Attendance, sessions, feedback.</p><h2>Materials</h2><p>Link the slides and recordings.</p>",
        "<h2>Diễn biến</h2><p>Kể lại sự kiện trong vài câu.</p><h2>Điểm nhấn</h2><ul><li>…</li></ul><h2>Con số</h2><p>Số người dự, số phiên, phản hồi.</p><h2>Tài liệu</h2><p>Gắn liên kết bài trình bày và bản ghi.</p>"));

    public static readonly IReadOnlyList<Definition> All =
    [
        new("blank-team", SiteType.Team, "Blank team site", "A team site with only the default libraries.", []),
        new("blank-communication", SiteType.Communication, "Blank communication site", "A communication site with only the default libraries.", []),

        // ---- Team sites ----
        new("team-standard", SiteType.Team, "Standard team", "News, documents, links and activity of a team.",
        [
            FilesLink(),
            Home(
                Main(
                    [News("News", "Tin tức"), Docs()],
                    [
                        Links("Quick links", "Liên kết nhanh", Link("Documents", "Tài liệu", FilesUrl()), Link("Site contents", "Nội dung site", ContentsUrl())),
                        Activity(),
                    ])),
        ]),
        new("team-project", SiteType.Team, "Project", "Plan, design, meetings and progress of a project.",
        [
            Folder("Plans", "Kế hoạch"), Folder("Design", "Thiết kế"), Folder("Progress reports", "Báo cáo tiến độ"),
            Library("Meeting notes", "Biên bản họp"),
            A("addLibraryColumn", new { library = N("Meeting notes", "Biên bản họp"), names = N("Meeting date", "Ngày họp"), type = "date_time" }),
            A("addLibraryColumn", new { names = N("Status", "Trạng thái"), type = "choice", choices = new[] { "Draft", "In review", "Final" } }),
            Page("Project charter", "Điều lệ dự án", One(Html(
                "<h2>Goals</h2><p>What the project delivers, and how you will know it succeeded.</p><h2>Scope</h2><p>What is in, and what is not.</p><h2>Team</h2><p>Who decides, who does the work, who is kept informed.</p><h2>Milestones</h2><p>The dates everyone works towards.</p>",
                "<h2>Mục tiêu</h2><p>Dự án mang lại gì, và dựa vào đâu để biết đã thành công.</p><h2>Phạm vi</h2><p>Làm những gì, không làm những gì.</p><h2>Nhân sự</h2><p>Ai quyết định, ai làm, ai cần được báo.</p><h2>Mốc</h2><p>Các ngày cả nhóm hướng tới.</p>"))),
            List("Project tracker", "Theo dõi dự án", ListTemplate.WorkProgress), List("Issue tracker", "Theo dõi vấn đề", ListTemplate.Issues),
            List("Project events", "Lịch dự án", ListTemplate.Events),
            PageTemplate("Status report", "Báo cáo tình hình", StatusReport),
            Theme("Teal"), FilesLink(), LibraryLink("Meeting notes", "Biên bản họp"),
            Home(
                One(Hero(
                    Tile("Project charter", "Điều lệ dự án", "Goals, scope and milestones.", "Mục tiêu, phạm vi và các mốc.", PageUrl("Project charter", "Điều lệ dự án")),
                    Tile("Project tracker", "Theo dõi dự án", "Who does what, by when.", "Ai làm gì, đến khi nào.", ListUrl("Project tracker", "Theo dõi dự án")),
                    Tile("Issue tracker", "Theo dõi vấn đề", "What is in the way.", "Những gì đang vướng.", ListUrl("Issue tracker", "Theo dõi vấn đề")))),
                Main([News("Project news", "Tin dự án"), Docs()], [Countdown("Next milestone", "Mốc tiếp theo", 30), Events("Project events", "Lịch dự án", "compact"), People("Project leads", "Phụ trách dự án"), Activity()])),
        ]),
        new("team-department", SiteType.Team, "Department team", "Documents, reports and forms a department works on.",
        [
            Folder("Incoming", "Văn bản đến"), Folder("Outgoing", "Văn bản đi"), Folder("Reports", "Báo cáo"), Library("Forms", "Biểu mẫu"),
            List("Department calendar", "Lịch phòng ban", ListTemplate.Events),
            Theme("Ocean"), FilesLink(), LibraryLink("Forms", "Biểu mẫu"),
            Home(Main(
                [News("Department news", "Tin phòng ban"), Docs()],
                [
                    Links("Quick links", "Liên kết nhanh", Link("Forms", "Biểu mẫu", LibraryUrl("Forms", "Biểu mẫu")), Link("Department calendar", "Lịch phòng ban", ListUrl("Department calendar", "Lịch phòng ban"))),
                    Events("Department calendar", "Lịch phòng ban", "compact"), People("Contacts", "Liên hệ"),
                ])),
        ]),
        new("team-training", SiteType.Team, "Training design", "Courses, materials and recordings a training team prepares.",
        [
            Library("Course materials", "Tài liệu khoá học"),
            Page("Getting started", "Bắt đầu", One(Html(
                "<h2>How we design a course</h2><ol><li>Agree who it is for and what they will be able to do.</li><li>Outline the sessions.</li><li>Prepare the materials in Course materials.</li><li>Try it with a small group, then improve it.</li></ol>",
                "<h2>Cách nhóm thiết kế khoá học</h2><ol><li>Thống nhất khoá học dành cho ai và sau khoá họ làm được gì.</li><li>Phác các buổi học.</li><li>Soạn tài liệu trong thư viện Tài liệu khoá học.</li><li>Dạy thử với nhóm nhỏ rồi chỉnh lại.</li></ol>"))),
            A("addLibraryColumn", new { library = N("Course materials", "Tài liệu khoá học"), names = N("Level", "Cấp độ"), type = "choice", choices = new[] { "Beginner", "Intermediate", "Advanced" } }),
            Library("Recordings", "Bản ghi"), List("Training calendar", "Lịch đào tạo", ListTemplate.Events), List("Course production", "Tiến độ soạn khoá học", ListTemplate.ContentScheduler),
            Theme("Forest"), LibraryLink("Course materials", "Tài liệu khoá học"), LibraryLink("Recordings", "Bản ghi"),
            Home(
                One(Hero(
                    Tile("Getting started", "Bắt đầu", "How we design a course.", "Cách nhóm thiết kế khoá học.", PageUrl("Getting started", "Bắt đầu")),
                    Tile("Course production", "Tiến độ soạn khoá học", "What is being written, by whom.", "Nội dung nào đang soạn, ai soạn.", ListUrl("Course production", "Tiến độ soạn khoá học")))),
                Main([Docs("Course materials", "Tài liệu khoá học"), News("News", "Tin tức", "list")], [Countdown("Next course starts", "Khoá tiếp theo bắt đầu", 30), Events("Training calendar", "Lịch đào tạo", "compact")])),
        ]),
        new("team-course", SiteType.Team, "Training course", "One course: schedule, materials and announcements for its learners.",
        [
            Library("Course materials", "Tài liệu khoá học"), Library("Assignments", "Bài tập"), List("Class schedule", "Lịch học", ListTemplate.Events),
            Page("About this course", "Về khoá học", Main(
                [Html("<h2>What you will learn</h2><ul><li>…</li></ul><h2>Who it is for</h2><p>Describe the learners and what they should already know.</p><h2>How you are assessed</h2><p>Assignments, tests and what a pass takes.</p>",
                    "<h2>Bạn sẽ học được gì</h2><ul><li>…</li></ul><h2>Dành cho ai</h2><p>Mô tả người học và những gì họ cần biết trước.</p><h2>Đánh giá</h2><p>Bài tập, bài kiểm tra và điều kiện đạt.</p>")],
                [People("Instructors", "Giảng viên")])),
            Theme("Forest"), LibraryLink("Course materials", "Tài liệu khoá học"), LibraryLink("Assignments", "Bài tập"),
            Home(
                One(Hero(
                    Tile("About this course", "Về khoá học", "What you will learn and how you are assessed.", "Nội dung học và cách đánh giá.", PageUrl("About this course", "Về khoá học")),
                    Tile("Course materials", "Tài liệu khoá học", "Slides, readings and recordings.", "Bài giảng, tài liệu đọc và bản ghi.", LibraryUrl("Course materials", "Tài liệu khoá học")))),
                Main([News("Announcements", "Thông báo", "list"), Docs("Course materials", "Tài liệu khoá học")], [Events("Class schedule", "Lịch học", "compact"), Links("Hand in your work", "Nộp bài", Link("Assignments", "Bài tập", LibraryUrl("Assignments", "Bài tập")))])),
        ]),
        new("team-crisis", SiteType.Team, "Crisis response team", "Plan, tasks and messages of the team that handles an incident.",
        [
            Page("Latest update", "Cập nhật mới nhất", One(Html(
                "<h2>Situation</h2><p>What is known, and since when.</p><h2>Impact</h2><p>Who and what is affected.</p><h2>What we are doing</h2><ul><li>…</li></ul><h2>Next update</h2><p>Say when people will hear from you again.</p>",
                "<h2>Tình hình</h2><p>Đã biết những gì, từ khi nào.</p><h2>Ảnh hưởng</h2><p>Ai và những gì bị ảnh hưởng.</p><h2>Đang xử lý</h2><ul><li>…</li></ul><h2>Lần cập nhật tới</h2><p>Nói rõ khi nào sẽ có tin tiếp theo.</p>"))),
            List("Response plan", "Kế hoạch ứng phó", ListTemplate.WorkProgress), List("Message schedule", "Lịch phát thông tin", ListTemplate.ContentScheduler), List("Issues", "Vấn đề", ListTemplate.Issues),
            Theme("Ruby"), FilesLink(),
            Home(
                One(Hero(
                    Tile("Latest update", "Cập nhật mới nhất", "Situation, impact and next steps.", "Tình hình, ảnh hưởng và bước tiếp theo.", PageUrl("Latest update", "Cập nhật mới nhất")),
                    Tile("Response plan", "Kế hoạch ứng phó", "Who does what now.", "Ai làm gì lúc này.", ListUrl("Response plan", "Kế hoạch ứng phó")),
                    Tile("Message schedule", "Lịch phát thông tin", "What we say, where and when.", "Nói gì, ở đâu, khi nào.", ListUrl("Message schedule", "Lịch phát thông tin")))),
                Main([Items("Issues", "Vấn đề"), Docs()], [People("Response leads", "Phụ trách ứng phó"), Activity()])),
        ]),
        new("team-onboarding", SiteType.Team, "Onboarding team", "How a team welcomes someone new: checklist, training and people.",
        [
            List("Onboarding checklist", "Việc cho người mới", ListTemplate.Onboarding), List("Team events", "Lịch nhóm", ListTemplate.Events),
            Page("Training", "Đào tạo", One(Html("<h2>First week</h2><ul><li>Tools and accounts</li><li>Security and data protection</li></ul><h2>First month</h2><ul><li>How our team works</li><li>Our customers and products</li></ul>",
                "<h2>Tuần đầu</h2><ul><li>Công cụ và tài khoản</li><li>An toàn thông tin và bảo vệ dữ liệu</li></ul><h2>Tháng đầu</h2><ul><li>Cách nhóm làm việc</li><li>Khách hàng và sản phẩm</li></ul>"))),
            Page("How we work", "Cách chúng ta làm việc", One(Html("<h2>Meetings</h2><p>Which ones, when, and what to prepare.</p><h2>Where things are</h2><p>Where files, tasks and decisions are kept.</p><h2>Asking for help</h2><p>Whom to ask about what.</p>",
                "<h2>Họp</h2><p>Có những cuộc họp nào, lúc nào, cần chuẩn bị gì.</p><h2>Mọi thứ ở đâu</h2><p>Tệp, công việc và quyết định được lưu ở đâu.</p><h2>Cần giúp đỡ</h2><p>Hỏi ai về việc gì.</p>"))),
            Page("Meet the team", "Gặp gỡ cả nhóm", One(Html("<p>Add your colleagues to the list below, with what each of them can help with.</p>", "<p>Thêm đồng nghiệp vào danh sách bên dưới, kèm việc mỗi người có thể giúp.</p>"), People("The team", "Cả nhóm"))),
            Theme("Violet"), FilesLink(),
            Home(
                Wide(Banner("Welcome to the team", "Chào mừng bạn đến với nhóm", "Everything for your first weeks is here.", "Mọi thứ cho những tuần đầu của bạn đều ở đây.")),
                Main([Items("Onboarding checklist", "Việc cho người mới"), News("News", "Tin tức", "list")],
                [
                    Links("Start here", "Bắt đầu từ đây", Link("Training", "Đào tạo", PageUrl("Training", "Đào tạo")), Link("How we work", "Cách chúng ta làm việc", PageUrl("How we work", "Cách chúng ta làm việc")), Link("Meet the team", "Gặp gỡ cả nhóm", PageUrl("Meet the team", "Gặp gỡ cả nhóm"))),
                    Events("Team events", "Lịch nhóm", "compact"), People("Your contacts", "Người hỗ trợ bạn"),
                ])),
        ]),
        new("team-event", SiteType.Team, "Event planning", "Tasks, budget files and messages of a team preparing an event.",
        [
            Folder("Budget", "Ngân sách"), Folder("Suppliers", "Nhà cung cấp"), Folder("Design", "Thiết kế"),
            Page("About the event", "Về sự kiện", One(Html("<h2>Purpose</h2><p>Why we hold it and what guests should take away.</p><h2>Date and place</h2><p>…</p><h2>Audience</h2><p>Who comes, and how many.</p><h2>Budget</h2><p>The total, and who approves spending.</p>",
                "<h2>Mục đích</h2><p>Vì sao tổ chức và khách mời nhận được gì.</p><h2>Thời gian, địa điểm</h2><p>…</p><h2>Khách mời</h2><p>Mời ai, bao nhiêu người.</p><h2>Ngân sách</h2><p>Tổng số và người duyệt chi.</p>"))),
            Page("Previous events", "Sự kiện đã tổ chức", One(Html("<p>For each past event: the date, what went well, what to change, and a link to its files.</p>", "<p>Với mỗi sự kiện đã qua: ngày, điều làm tốt, điều cần đổi và liên kết tới tài liệu.</p>"))),
            List("Planning tasks", "Việc chuẩn bị", ListTemplate.WorkProgress), List("Event programme", "Chương trình sự kiện", ListTemplate.EventItinerary),
            List("Message schedule", "Lịch truyền thông", ListTemplate.ContentScheduler), List("Team calendar", "Lịch nhóm", ListTemplate.Events),
            PageTemplate("Event recap", "Tổng kết sự kiện", EventRecap), PageTemplate("Status report", "Báo cáo tình hình", StatusReport),
            Theme("Sunset"), FilesLink(),
            Home(
                One(Hero(
                    Tile("About the event", "Về sự kiện", "Purpose, date, audience and budget.", "Mục đích, thời gian, khách mời và ngân sách.", PageUrl("About the event", "Về sự kiện")),
                    Tile("Planning tasks", "Việc chuẩn bị", "Who does what, by when.", "Ai làm gì, đến khi nào.", ListUrl("Planning tasks", "Việc chuẩn bị")),
                    Tile("Event programme", "Chương trình sự kiện", "Sessions, speakers and rooms.", "Phiên, diễn giả và phòng.", ListUrl("Event programme", "Chương trình sự kiện")))),
                Main([Docs(), News("Updates", "Cập nhật", "list")], [Countdown("Event day", "Ngày diễn ra sự kiện", 60), Events("Team calendar", "Lịch nhóm", "compact"), People("Organisers", "Ban tổ chức"), Activity()])),
        ]),
        new("team-helpdesk", SiteType.Team, "IT help desk", "Tickets, devices and answers for the people IT supports.",
        [
            List("Tickets", "Yêu cầu hỗ trợ", ListTemplate.Issues), List("Devices", "Thiết bị", ListTemplate.Assets), List("Maintenance calendar", "Lịch bảo trì", ListTemplate.Events),
            Page("FAQs", "Câu hỏi thường gặp", Faq(
                ("I cannot sign in", "Tôi không đăng nhập được", "Check the spelling of your address, then use “Forgot password”. If it still fails, open a ticket.", "Kiểm tra lại địa chỉ đăng nhập rồi dùng “Quên mật khẩu”. Nếu vẫn không được, hãy gửi yêu cầu hỗ trợ."),
                ("How do I get a new device?", "Làm sao để xin thiết bị mới?", "Open a ticket with the reason and the date you need it. Your manager approves it.", "Gửi yêu cầu hỗ trợ, ghi lý do và ngày cần. Quản lý của bạn duyệt."),
                ("I deleted a file by mistake", "Tôi lỡ xoá tệp", "Look in the recycle bin first: you can restore it yourself.", "Hãy tìm trong thùng rác trước: bạn tự khôi phục được."))),
            PageTemplate("FAQ page", "Trang hỏi đáp", Faq(("Question", "Câu hỏi", "Answer in a sentence or two.", "Trả lời trong một, hai câu."))),
            Theme("Slate"), FilesLink(),
            Home(
                Wide(Banner("How can we help?", "Chúng tôi giúp gì được cho bạn?", "Look for an answer first, or tell us what is wrong.", "Hãy tìm câu trả lời trước, hoặc cho chúng tôi biết bạn gặp vấn đề gì.")),
                Two([Call("Something is not working?", "Có gì đó không hoạt động?", "Open a ticket", "Gửi yêu cầu hỗ trợ", ListUrl("Tickets", "Yêu cầu hỗ trợ"))], [Call("Common questions, answered", "Giải đáp các câu hỏi thường gặp", "Read the FAQs", "Xem hỏi đáp", PageUrl("FAQs", "Câu hỏi thường gặp"))]),
                Main([Items("Tickets", "Yêu cầu hỗ trợ")],
                [
                    Links("Quick links", "Liên kết nhanh", Link("Devices", "Thiết bị", ListUrl("Devices", "Thiết bị")), Link("Documents", "Tài liệu", FilesUrl())),
                    Events("Maintenance calendar", "Lịch bảo trì", "compact"), People("Support team", "Nhóm hỗ trợ"),
                ])),
        ]),
        new("team-retail", SiteType.Team, "Retail management", "News, targets and guidance for the people who run stores.",
        [
            Folder("Targets", "Chỉ tiêu"), Folder("Promotions", "Khuyến mại"), Library("Store guides", "Hướng dẫn cửa hàng"), List("Store calendar", "Lịch cửa hàng", ListTemplate.Events),
            List("Store requests", "Yêu cầu từ cửa hàng", ListTemplate.Requests),
            PageTemplate("Event recap", "Tổng kết sự kiện", EventRecap),
            Theme("Sunset"), FilesLink(), LibraryLink("Store guides", "Hướng dẫn cửa hàng"),
            Home(
                One(News("Store news", "Tin cửa hàng")),
                Main([Docs(), Call("A store needs something?", "Cửa hàng cần hỗ trợ?", "Send a request", "Gửi yêu cầu", ListUrl("Store requests", "Yêu cầu từ cửa hàng"))],
                [
                    Links("For store managers", "Dành cho cửa hàng trưởng", Link("Store guides", "Hướng dẫn cửa hàng", LibraryUrl("Store guides", "Hướng dẫn cửa hàng")), Link("Store calendar", "Lịch cửa hàng", ListUrl("Store calendar", "Lịch cửa hàng"))),
                    Events("Store calendar", "Lịch cửa hàng", "compact"), People("Regional contacts", "Liên hệ khu vực"),
                ])),
        ]),
        new("team-store", SiteType.Team, "Store team", "Tasks, stock and news of the people in one store.",
        [
            List("Inventory", "Hàng tồn", ListTemplate.Custom),
            A("addListColumn", new { list = N("Inventory", "Hàng tồn"), names = N("Item code", "Mã hàng"), type = "text" }),
            A("addListColumn", new { list = N("Inventory", "Hàng tồn"), names = N("In stock", "Số lượng tồn"), type = "number" }),
            A("addListColumn", new { list = N("Inventory", "Hàng tồn"), names = N("Reorder at", "Đặt thêm khi còn"), type = "number" }),
            A("addListColumn", new { list = N("Inventory", "Hàng tồn"), names = N("Shelf", "Kệ"), type = "text" }),
            List("Store calendar", "Lịch cửa hàng", ListTemplate.Events), List("Daily tasks", "Việc hằng ngày", ListTemplate.WorkProgress),
            Theme("Teal"), FilesLink(),
            Home(
                Wide(Banner("Our store today", "Cửa hàng hôm nay", "News, tasks and stock in one place.", "Tin tức, công việc và hàng tồn ở một nơi.")),
                Main([News("Store news", "Tin cửa hàng", "list"), Items("Inventory", "Hàng tồn"), Docs()],
                [
                    Links("Quick links", "Liên kết nhanh", Link("Daily tasks", "Việc hằng ngày", ListUrl("Daily tasks", "Việc hằng ngày")), Link("Documents", "Tài liệu", FilesUrl())),
                    Countdown("Next promotion", "Đợt khuyến mại tới", 14), Events("Store calendar", "Lịch cửa hàng", "compact"), People("Managers on duty", "Quản lý trực"),
                ])),
        ]),

        // ---- Communication sites ----
        new("comm-topic", SiteType.Communication, "Standard communication", "News, events and documents on a topic, for many readers.",
        [
            Footer(), List("Events", "Sự kiện", ListTemplate.Events), Page("About", "Giới thiệu", One(Html("<p>What this site is about, who looks after it, and how to reach them.</p>", "<p>Site này nói về điều gì, ai phụ trách và liên hệ thế nào.</p>"), People("Contacts", "Liên hệ"))),
            FilesLink(),
            Home(
                One(Hero(
                    Tile("About", "Giới thiệu", "What this site is for.", "Site này dùng để làm gì.", PageUrl("About", "Giới thiệu")),
                    Tile("Events", "Sự kiện", "What is coming up.", "Những gì sắp diễn ra.", ListUrl("Events", "Sự kiện")),
                    Tile("Documents", "Tài liệu", "Files to read and download.", "Tệp để xem và tải.", FilesUrl()))),
                One(News("News", "Tin tức")), One(Events("Events", "Sự kiện")), One(Docs())),
        ]),
        new("comm-home", SiteType.Communication, "Organisation home", "The front door of the organisation: news, events, links and sites.",
        [
            Header("extended", "strong"), Footer(), List("Events", "Sự kiện", ListTemplate.Events),
            Page("Who we are", "Chúng ta là ai", One(Html("<h2>Our mission</h2><p>Why the organisation exists.</p><h2>Our story</h2><p>Where we started and where we are now.</p><h2>Our values</h2><ul><li>…</li></ul>", "<h2>Sứ mệnh</h2><p>Vì sao tổ chức tồn tại.</p><h2>Câu chuyện</h2><p>Bắt đầu từ đâu và đang ở đâu.</p><h2>Giá trị</h2><ul><li>…</li></ul>"))),
            Page("What's happening", "Đang diễn ra", One(News("News", "Tin tức", "tiles", 6), Events("Events", "Sự kiện"))),
            Page("Resources", "Tài nguyên", One(Html("<p>Forms, policies and tools everyone needs.</p>", "<p>Biểu mẫu, quy định và công cụ mọi người đều cần.</p>"), Docs())),
            Theme("Ocean"), FooterContents(),
            Home(
                One(Hero(
                    Tile("Who we are", "Chúng ta là ai", "Mission, story and values.", "Sứ mệnh, câu chuyện và giá trị.", PageUrl("Who we are", "Chúng ta là ai")),
                    Tile("What's happening", "Đang diễn ra", "News and events.", "Tin tức và sự kiện.", PageUrl("What's happening", "Đang diễn ra")),
                    Tile("Resources", "Tài nguyên", "Forms, policies and tools.", "Biểu mẫu, quy định và công cụ.", PageUrl("Resources", "Tài nguyên")))),
                Main([News("News", "Tin tức")], [Countdown("Next all-hands meeting", "Cuộc họp toàn thể tới", 30), Part("worldClock", new { zones = new[] { new { zone = "Asia/Ho_Chi_Minh", label = N("Hanoi", "Hà Nội") }, new { zone = "Europe/London", label = N("London", "Luân Đôn") }, new { zone = "America/New_York", label = N("New York", "New York") } }, title = N("Our offices", "Các văn phòng") })]),
                One(Events("Events", "Sự kiện")),
                Soft(Part("sites", new { source = "following", count = 6, layout = "cards", title = N("Sites you follow", "Site bạn theo dõi") }))),
        ]),
        new("comm-internal", SiteType.Communication, "Internal communications", "News and resources for the whole organisation.",
        [
            Header("extended", "strong"), Footer(), Library("Brand resources", "Tài nguyên thương hiệu"), Theme("Violet"),
            A("addNavigationLink", new { titles = N("Resources", "Tài nguyên"), target = "library", library = N("Brand resources", "Tài nguyên thương hiệu") }), FooterContents(),
            Home(One(News("News", "Tin tức", "topStory", 6)), Main([Docs("Brand resources", "Tài nguyên thương hiệu")], [People("Communications team", "Nhóm truyền thông")])),
        ]),
        new("comm-department", SiteType.Communication, "Department", "The public face of a department: people, priorities, news and documents.",
        [
            Header("standard", "soft"), Footer(), List("Events", "Sự kiện", ListTemplate.Events),
            Page("Our leadership", "Ban lãnh đạo", One(Html("<p>Who leads the department and what each person looks after.</p>", "<p>Ai lãnh đạo phòng ban và mỗi người phụ trách gì.</p>"), People("Leadership", "Lãnh đạo"))),
            Page("Our teams", "Các nhóm", Three(Html("<h3>Team one</h3><p>What they do and whom to contact.</p>", "<h3>Nhóm một</h3><p>Làm việc gì, liên hệ ai.</p>"), Html("<h3>Team two</h3><p>What they do and whom to contact.</p>", "<h3>Nhóm hai</h3><p>Làm việc gì, liên hệ ai.</p>"), Html("<h3>Team three</h3><p>What they do and whom to contact.</p>", "<h3>Nhóm ba</h3><p>Làm việc gì, liên hệ ai.</p>"))),
            Page("Vision and priorities", "Tầm nhìn và ưu tiên", One(Html("<h2>Vision</h2><p>Where the department is heading.</p><h2>Priorities this year</h2><ol><li>…</li></ol>", "<h2>Tầm nhìn</h2><p>Phòng ban hướng tới đâu.</p><h2>Ưu tiên năm nay</h2><ol><li>…</li></ol>"))),
            PageTemplate("Newsletter", "Bản tin", One(Html("<h2>In this issue</h2><p>Three things to know this month.</p><h2>People</h2><p>Who joined, who changed role.</p><h2>Dates</h2><ul><li>…</li></ul>", "<h2>Trong số này</h2><p>Ba điều cần biết trong tháng.</p><h2>Con người</h2><p>Ai mới vào, ai đổi vị trí.</p><h2>Lịch</h2><ul><li>…</li></ul>"))),
            PageTemplate("Event recap", "Tổng kết sự kiện", EventRecap),
            Theme("Ocean"), FilesLink(),
            Home(
                One(Hero(
                    Tile("Vision and priorities", "Tầm nhìn và ưu tiên", "Where we are heading.", "Chúng tôi hướng tới đâu.", PageUrl("Vision and priorities", "Tầm nhìn và ưu tiên")),
                    Tile("Our teams", "Các nhóm", "Who does what.", "Ai làm việc gì.", PageUrl("Our teams", "Các nhóm")),
                    Tile("Our leadership", "Ban lãnh đạo", "Meet the people in charge.", "Gặp những người phụ trách.", PageUrl("Our leadership", "Ban lãnh đạo")))),
                Main([News("News", "Tin tức")], [Links("Quick links", "Liên kết nhanh", Link("Documents", "Tài liệu", FilesUrl()), Link("Events", "Sự kiện", ListUrl("Events", "Sự kiện"))), Events("Events", "Sự kiện", "compact"), People("Contacts", "Liên hệ")])),
        ]),
        new("comm-event", SiteType.Communication, "Event", "Agenda, speakers and materials of an event.",
        [
            Header("standard", "soft"), Footer(), Library("Event materials", "Tài liệu sự kiện"), List("Sessions", "Các phiên", ListTemplate.EventItinerary, nav: false),
            Page("Agenda", "Chương trình", One(Items("Sessions", "Các phiên", 50))),
            Page("Speakers", "Diễn giả", One(Html("<p>For each speaker: a photo, their role, and what they will talk about.</p>", "<p>Với mỗi diễn giả: ảnh, chức danh và nội dung trình bày.</p>"), People("Speakers", "Diễn giả"))),
            Page("FAQ", "Hỏi đáp", Faq(
                ("Where is it?", "Sự kiện ở đâu?", "Give the address, the room and how to get there.", "Ghi địa chỉ, phòng và cách đi."),
                ("How do I take part online?", "Tham gia trực tuyến thế nào?", "Give the link and when it opens.", "Ghi liên kết và giờ mở."),
                ("Will there be recordings?", "Có bản ghi không?", "Say where they will be posted and when.", "Ghi nơi đăng và thời điểm đăng."))),
            Theme("Sunset"), A("addNavigationLink", new { titles = N("Materials", "Tài liệu"), target = "library", library = N("Event materials", "Tài liệu sự kiện") }),
            Home(
                Wide(Banner("Join us", "Mời bạn tham dự", "Say what the event is, when and where.", "Cho biết sự kiện là gì, khi nào và ở đâu.")),
                Two([Countdown("Doors open in", "Khai mạc sau", 45)], [Call("See what is on", "Xem các phiên", "Open the agenda", "Xem chương trình", PageUrl("Agenda", "Chương trình"))]),
                Main([News("Updates", "Cập nhật")], [Links("Useful pages", "Trang hữu ích", Link("Speakers", "Diễn giả", PageUrl("Speakers", "Diễn giả")), Link("FAQ", "Hỏi đáp", PageUrl("FAQ", "Hỏi đáp")), Link("Materials", "Tài liệu", LibraryUrl("Event materials", "Tài liệu sự kiện"))), People("Organisers", "Ban tổ chức")])),
        ]),
        new("comm-crisis", SiteType.Communication, "Crisis communications", "Official updates and guidance during an incident.",
        [
            Header("compact", "strong"), Footer(), Library("Official guidance", "Hướng dẫn chính thức"),
            A("addLibraryColumn", new { library = N("Official guidance", "Hướng dẫn chính thức"), names = N("Effective from", "Hiệu lực từ"), type = "date_time" }),
            List("Briefings", "Lịch họp báo tin", ListTemplate.Events, nav: false),
            Page("News and updates", "Tin và cập nhật", One(News("Updates", "Cập nhật", "list", 10))),
            Page("Help and support", "Hỗ trợ", One(Html("<h2>In an emergency</h2><p>The number to call, day and night.</p><h2>For your work</h2><p>What to do if you cannot come in or cannot reach a system.</p><h2>For you and your family</h2><p>Whom to talk to, and what support there is.</p>",
                "<h2>Khi khẩn cấp</h2><p>Số điện thoại trực ngày đêm.</p><h2>Cho công việc</h2><p>Cần làm gì khi không đến được nơi làm việc hoặc không vào được hệ thống.</p><h2>Cho bạn và gia đình</h2><p>Liên hệ ai và có những hỗ trợ nào.</p>"), People("Contacts", "Liên hệ"))),
            Theme("Ruby"), A("addNavigationLink", new { titles = N("Guidance", "Hướng dẫn"), target = "library", library = N("Official guidance", "Hướng dẫn chính thức") }),
            Home(
                One(Hero(
                    Tile("Help and support", "Hỗ trợ", "Emergency contacts and support for you.", "Liên hệ khẩn cấp và hỗ trợ cho bạn.", PageUrl("Help and support", "Hỗ trợ")),
                    Tile("Official guidance", "Hướng dẫn chính thức", "What applies now.", "Quy định đang áp dụng.", LibraryUrl("Official guidance", "Hướng dẫn chính thức")))),
                Main([News("Updates", "Cập nhật")], [Events("Briefings", "Lịch họp báo tin", "compact"), People("Spokespeople", "Người phát ngôn")])),
        ]),
        new("comm-hr", SiteType.Communication, "Human resources", "Benefits, pay, careers and policies for every employee.",
        [
            Header("standard", "soft"), Footer(), Library("Policies", "Quy định"), Library("Forms", "Biểu mẫu"), List("HR events", "Sự kiện nhân sự", ListTemplate.Events, nav: false),
            Page("Benefits", "Phúc lợi", One(Html("<h2>Health</h2><p>Insurance, check-ups and how to claim.</p><h2>Time off</h2><p>Annual leave, sick leave, parental leave.</p><h2>Everyday</h2><p>Meals, travel and discounts.</p>", "<h2>Sức khoẻ</h2><p>Bảo hiểm, khám định kỳ và cách yêu cầu chi trả.</p><h2>Nghỉ phép</h2><p>Phép năm, nghỉ ốm, thai sản.</p><h2>Hằng ngày</h2><p>Bữa ăn, đi lại và ưu đãi.</p>"))),
            Page("Compensation", "Lương thưởng", One(Html("<h2>Pay day</h2><p>When salaries are paid and where to find your payslip.</p><h2>Reviews</h2><p>When pay is reviewed and how it is decided.</p>", "<h2>Ngày trả lương</h2><p>Lương được trả khi nào, xem phiếu lương ở đâu.</p><h2>Xét lương</h2><p>Khi nào xét và dựa trên điều gì.</p>"))),
            Page("Career", "Phát triển nghề nghiệp", One(Html("<h2>Grow in your role</h2><p>Training, mentoring and feedback.</p><h2>Move to another role</h2><p>Where open positions are posted and how to apply.</p>", "<h2>Phát triển trong công việc</h2><p>Đào tạo, người hướng dẫn và phản hồi.</p><h2>Chuyển vị trí</h2><p>Vị trí trống đăng ở đâu và ứng tuyển thế nào.</p>"))),
            Page("Culture", "Văn hoá", One(Html("<p>What we value, and how it shows in everyday work.</p>", "<p>Chúng ta coi trọng điều gì và điều đó thể hiện ra sao trong công việc hằng ngày.</p>"))),
            Theme("Teal"), LibraryLink("Policies", "Quy định"),
            Home(
                One(Hero(
                    Tile("Benefits", "Phúc lợi", "Health, time off and everyday perks.", "Sức khoẻ, nghỉ phép và ưu đãi.", PageUrl("Benefits", "Phúc lợi")),
                    Tile("Compensation", "Lương thưởng", "Pay days, payslips and reviews.", "Ngày lương, phiếu lương và xét lương.", PageUrl("Compensation", "Lương thưởng")),
                    Tile("Career", "Phát triển nghề nghiệp", "Grow here.", "Phát triển cùng tổ chức.", PageUrl("Career", "Phát triển nghề nghiệp")))),
                Main([News("News", "Tin tức"), Call("Need a form?", "Cần biểu mẫu?", "Open the forms", "Mở biểu mẫu", LibraryUrl("Forms", "Biểu mẫu"))], [Events("HR events", "Sự kiện nhân sự", "compact"), People("Ask HR", "Hỏi phòng Nhân sự")])),
        ]),
        new("comm-leadership", SiteType.Communication, "Leadership connection", "Leaders share where the organisation is going and answer questions.",
        [
            Header("standard", "soft"), Footer(), List("Leadership events", "Gặp gỡ lãnh đạo", ListTemplate.Events),
            Page("Our mission and goals", "Sứ mệnh và mục tiêu", One(Html("<h2>Mission</h2><p>…</p><h2>Goals this year</h2><ol><li>…</li></ol><h2>How we measure progress</h2><p>…</p>", "<h2>Sứ mệnh</h2><p>…</p><h2>Mục tiêu năm nay</h2><ol><li>…</li></ol><h2>Đo tiến độ thế nào</h2><p>…</p>"))),
            Page("Leadership team", "Ban lãnh đạo", One(Html("<p>A short introduction of each leader, and what they look after.</p>", "<p>Giới thiệu ngắn từng lãnh đạo và phần việc phụ trách.</p>"), People("Leaders", "Lãnh đạo"))),
            Theme("Slate"),
            Home(
                One(Hero(
                    Tile("Our mission and goals", "Sứ mệnh và mục tiêu", "Where we are going this year.", "Năm nay chúng ta đi tới đâu.", PageUrl("Our mission and goals", "Sứ mệnh và mục tiêu")),
                    Tile("Leadership team", "Ban lãnh đạo", "Who leads us.", "Những người dẫn dắt.", PageUrl("Leadership team", "Ban lãnh đạo")))),
                Main([News("From our leaders", "Chia sẻ từ lãnh đạo")], [Countdown("Next question time", "Buổi hỏi đáp tới", 21), Events("Leadership events", "Gặp gỡ lãnh đạo", "compact")])),
        ]),
        new("comm-learning", SiteType.Communication, "Learning central", "Courses, events and resources for everyone who wants to learn.",
        [
            Header("standard", "soft"), Footer(), Library("Learning resources", "Tài nguyên học tập"), List("Courses and events", "Khoá học và sự kiện", ListTemplate.Events),
            A("addLibraryColumn", new { library = N("Learning resources", "Tài nguyên học tập"), names = N("Topic", "Chủ đề"), type = "text" }),
            Theme("Forest"), LibraryLink("Learning resources", "Tài nguyên học tập"),
            Home(
                One(Hero(
                    Tile("Courses and events", "Khoá học và sự kiện", "See what is on and sign up.", "Xem lịch và đăng ký.", ListUrl("Courses and events", "Khoá học và sự kiện")),
                    Tile("Learning resources", "Tài nguyên học tập", "Learn in your own time.", "Tự học theo thời gian của bạn.", LibraryUrl("Learning resources", "Tài nguyên học tập")))),
                One(Events("Courses and events", "Khoá học và sự kiện")),
                Main([News("Learning news", "Tin học tập")], [Html("<h3>New here?</h3><p>Pick one course this month and tell your manager what you hope to get from it.</p>", "<h3>Bạn mới đến?</h3><p>Chọn một khoá học trong tháng này và nói với quản lý bạn muốn nhận được gì.</p>"), People("Learning team", "Nhóm đào tạo")])),
        ]),
        new("comm-onboarding", SiteType.Communication, "New employee onboarding", "Guides newcomers through their first weeks.",
        [
            Header("standard", "soft"), Footer(), List("Onboarding steps", "Các bước cho người mới", ListTemplate.Onboarding, nav: false),
            Page("Getting started", "Bắt đầu", One(Html("<h2>Before your first day</h2><p>Papers to bring and where to go.</p><h2>Your first day</h2><p>Who meets you, your desk, your accounts.</p><h2>Your first week</h2><p>People to meet and things to read.</p>", "<h2>Trước ngày đầu tiên</h2><p>Giấy tờ cần mang và nơi cần đến.</p><h2>Ngày đầu tiên</h2><p>Ai đón bạn, chỗ ngồi, tài khoản.</p><h2>Tuần đầu tiên</h2><p>Những người cần gặp và tài liệu nên đọc.</p>"))),
            Page("Onboarding checklist", "Danh sách việc cần làm", One(Items("Onboarding steps", "Các bước cho người mới", 50))),
            Page("Who we are", "Chúng ta là ai", One(Html("<h2>Our story</h2><p>…</p><h2>Our priorities</h2><ol><li>…</li></ol><h2>Our leaders</h2>", "<h2>Câu chuyện của chúng ta</h2><p>…</p><h2>Ưu tiên</h2><ol><li>…</li></ol><h2>Lãnh đạo</h2>"), People("Leaders", "Lãnh đạo"))),
            Page("Help and support", "Hỗ trợ", Faq(
                ("Whom do I ask about my pay and contract?", "Hỏi ai về lương và hợp đồng?", "Name the HR contact.", "Ghi người liên hệ ở phòng Nhân sự."),
                ("My computer does not work", "Máy tính của tôi không hoạt động", "Give the IT help desk address.", "Ghi địa chỉ hỗ trợ công nghệ thông tin."),
                ("I am not sure whom to ask", "Tôi không biết hỏi ai", "Ask your buddy or your manager.", "Hãy hỏi người hướng dẫn hoặc quản lý của bạn."))),
            PageTemplate("Meet a new colleague", "Giới thiệu đồng nghiệp mới", One(Html("<p>Introduce the newcomer: name, role and team.</p><h2>What they will work on</h2><p>…</p><h2>Outside work</h2><p>Something they are happy to share.</p>", "<p>Giới thiệu người mới: tên, vị trí và nhóm.</p><h2>Sẽ phụ trách</h2><p>…</p><h2>Ngoài công việc</h2><p>Điều bạn ấy muốn chia sẻ.</p>"))),
            Theme("Violet"),
            Home(
                Wide(Banner("Welcome aboard", "Chào mừng bạn", "We are glad you are here. Start with the three steps below.", "Rất vui có bạn. Hãy bắt đầu với ba bước bên dưới.")),
                One(Hero(
                    Tile("Getting started", "Bắt đầu", "Your first day and week.", "Ngày và tuần đầu tiên.", PageUrl("Getting started", "Bắt đầu")),
                    Tile("Onboarding checklist", "Danh sách việc cần làm", "Tick things off as you go.", "Đánh dấu dần từng việc.", PageUrl("Onboarding checklist", "Danh sách việc cần làm")),
                    Tile("Who we are", "Chúng ta là ai", "Our story and priorities.", "Câu chuyện và ưu tiên.", PageUrl("Who we are", "Chúng ta là ai")))),
                Main([News("News", "Tin tức")], [Links("Need help?", "Cần hỗ trợ?", Link("Help and support", "Hỗ trợ", PageUrl("Help and support", "Hỗ trợ"))), People("Your contacts", "Người hỗ trợ bạn")])),
        ]),
        new("comm-brand", SiteType.Communication, "Brand central", "Logos, colours, templates and the rules for using them.",
        [
            Header("extended", "strong"), Footer(), Library("Brand assets", "Tài sản thương hiệu"), Library("Document templates", "Mẫu tài liệu"),
            A("addLibraryColumn", new { library = N("Brand assets", "Tài sản thương hiệu"), names = N("Kind", "Loại"), type = "choice", choices = new[] { "Logo", "Photo", "Icon", "Font", "Video" } }),
            Page("Brand strategy", "Chiến lược thương hiệu", One(Html("<h2>What we promise</h2><p>One sentence people should remember.</p><h2>Our personality</h2><p>Three words, and what each means in practice.</p><h2>Our voice</h2><p>How we write, with an example of what we do not write.</p>", "<h2>Lời hứa</h2><p>Một câu mọi người nên nhớ.</p><h2>Tính cách</h2><p>Ba từ và ý nghĩa của từng từ trong thực tế.</p><h2>Giọng điệu</h2><p>Chúng ta viết thế nào, kèm ví dụ về cách không nên viết.</p>"))),
            Page("Using the brand", "Sử dụng thương hiệu", Two([Html("<h2>Do</h2><ul><li>Leave clear space around the logo.</li><li>Use the colours as given.</li><li>Start from a template.</li></ul>", "<h2>Nên</h2><ul><li>Chừa khoảng trống quanh logo.</li><li>Dùng đúng mã màu đã cho.</li><li>Bắt đầu từ mẫu có sẵn.</li></ul>")], [Html("<h2>Do not</h2><ul><li>Stretch or recolour the logo.</li><li>Put it on a busy photo.</li><li>Use old versions.</li></ul>", "<h2>Không nên</h2><ul><li>Kéo giãn hoặc đổi màu logo.</li><li>Đặt logo lên ảnh rối.</li><li>Dùng phiên bản cũ.</li></ul>")])),
            Page("Help centre", "Trợ giúp", Faq(
                ("May a partner use our logo?", "Đối tác dùng logo của chúng ta được không?", "Say who approves it and how to ask.", "Ghi ai duyệt và cách xin phép."),
                ("Which file format do I need?", "Tôi cần định dạng tệp nào?", "SVG or PDF for print, PNG for screens.", "SVG hoặc PDF để in, PNG cho màn hình."))),
            Theme("Violet"), LibraryLink("Brand assets", "Tài sản thương hiệu"), LibraryLink("Document templates", "Mẫu tài liệu"),
            Home(
                One(Hero(
                    Tile("Brand assets", "Tài sản thương hiệu", "Logos, photos, icons and fonts.", "Logo, ảnh, biểu tượng và phông chữ.", LibraryUrl("Brand assets", "Tài sản thương hiệu")),
                    Tile("Using the brand", "Sử dụng thương hiệu", "What to do and what to avoid.", "Điều nên và không nên làm.", PageUrl("Using the brand", "Sử dụng thương hiệu")),
                    Tile("Document templates", "Mẫu tài liệu", "Letters, slides and reports.", "Thư, bài trình bày và báo cáo.", LibraryUrl("Document templates", "Mẫu tài liệu")))),
                Main([Docs("Brand assets", "Tài sản thương hiệu")], [Links("Learn more", "Tìm hiểu thêm", Link("Brand strategy", "Chiến lược thương hiệu", PageUrl("Brand strategy", "Chiến lược thương hiệu")), Link("Help centre", "Trợ giúp", PageUrl("Help centre", "Trợ giúp"))), People("Brand team", "Nhóm thương hiệu")])),
        ]),
        new("comm-showcase", SiteType.Communication, "Showcase", "Pictures and stories of a product, a team or an event.",
        [
            Header("standard", "soft"), Footer(), Library("Photos and videos", "Ảnh và video"),
            Page("The story", "Câu chuyện", One(Html("<p>Tell it in the order it happened: the need, the idea, the result.</p>", "<p>Kể theo trình tự: nhu cầu, ý tưởng, kết quả.</p>"))),
            Theme("Night"), LibraryLink("Photos and videos", "Ảnh và video"),
            Home(
                One(Part("hero", new { layout = "layers", items = new[]
                {
                    Tile("Show it in one sentence", "Giới thiệu trong một câu", "Add a large picture here: choose this web part and pick an image.", "Thêm một ảnh lớn ở đây: chọn khối này rồi chọn ảnh.", PageUrl("The story", "Câu chuyện")),
                    Tile("Photos and videos", "Ảnh và video", "Look around.", "Xem thêm.", LibraryUrl("Photos and videos", "Ảnh và video")),
                } })),
                One(Docs("Photos and videos", "Ảnh và video"))),
        ]),
        new("comm-volunteer", SiteType.Communication, "Volunteer centre", "Joining, training and upcoming activities for volunteers.",
        [
            Header("standard", "soft"), Footer(), Library("Files and forms", "Tệp và biểu mẫu"), List("Activities", "Hoạt động", ListTemplate.Events),
            Page("About us", "Về chúng tôi", One(Html("<h2>Whom we help</h2><p>…</p><h2>What volunteers do</h2><p>…</p>", "<h2>Chúng tôi giúp ai</h2><p>…</p><h2>Tình nguyện viên làm gì</h2><p>…</p>"), People("Coordinators", "Điều phối viên"))),
            Page("New volunteers", "Tình nguyện viên mới", One(Html("<ol><li>Fill in the registration form (Files and forms).</li><li>Meet a coordinator.</li><li>Take the training.</li><li>Sign up for an activity.</li></ol>", "<ol><li>Điền đơn đăng ký (trong Tệp và biểu mẫu).</li><li>Gặp điều phối viên.</li><li>Tham gia buổi hướng dẫn.</li><li>Đăng ký một hoạt động.</li></ol>"))),
            Page("Training", "Hướng dẫn", One(Html("<h2>Everyone</h2><p>Safety, respect and confidentiality.</p><h2>By activity</h2><p>What each activity needs you to know.</p>", "<h2>Mọi người</h2><p>An toàn, tôn trọng và bảo mật.</p><h2>Theo hoạt động</h2><p>Mỗi hoạt động cần biết những gì.</p>"))),
            Theme("Forest"), LibraryLink("Files and forms", "Tệp và biểu mẫu"),
            Home(
                One(Hero(
                    Tile("New volunteers", "Tình nguyện viên mới", "Four steps to join.", "Bốn bước để tham gia.", PageUrl("New volunteers", "Tình nguyện viên mới")),
                    Tile("Activities", "Hoạt động", "Pick one and sign up.", "Chọn một hoạt động và đăng ký.", ListUrl("Activities", "Hoạt động")),
                    Tile("Training", "Hướng dẫn", "Be ready for your first day.", "Sẵn sàng cho ngày đầu tiên.", PageUrl("Training", "Hướng dẫn")))),
                Main([News("News", "Tin tức"), Call("Want to help?", "Bạn muốn giúp sức?", "Join us", "Tham gia", PageUrl("New volunteers", "Tình nguyện viên mới"))], [Countdown("Next big day", "Ngày hội tới", 30), Events("Activities", "Hoạt động", "compact")])),
        ]),
    ];
}
