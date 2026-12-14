namespace Madarik.Infrastructure.Seeding.Data;

internal enum DemoLevel { Beginner, Intermediate, Advanced }

/// <summary>Where a course's videos come from: the channel is credited on the course page in both languages.</summary>
internal sealed record DemoVideoSource(string ChannelNameEn, string ChannelNameAr, string ChannelUrl, string PlaylistUrl);

/// <summary>One YouTube video, embedded through VideoEmbedAllowlist (youtube-nocookie). Minutes come from the playlist page.</summary>
/// <param name="Seconds">The video's real length, read from the YouTube player on 2026-12-05. A rounded-up minute count
/// made short lessons impossible to finish (80% of "1:00" is more than a 47-second video can give).</param>
internal sealed record DemoLesson(string TitleEn, string TitleAr, string VideoId, int Seconds);

internal sealed record DemoSection(string TitleEn, string TitleAr, IReadOnlyList<DemoLesson> Lessons);

/// <summary>The answer options are shown in both languages as written, so they are code or names, never sentences.</summary>
internal sealed record DemoQuizQuestion(string TextEn, string TextAr, string A, string B, string C, string D, int Correct);

internal sealed record DemoQuiz(string TitleEn, string TitleAr, IReadOnlyList<DemoQuizQuestion> Questions);

internal sealed record DemoAnnouncement(string Title, string Content, bool IsPinned);

internal sealed record DemoCourse(
    string Slug,
    string CategorySlug,
    string InstructorKey,
    string ThumbnailUrl,
    decimal Price,
    bool IsPopular,
    DemoLevel Level,
    string TitleEn,
    string TitleAr,
    string SummaryEn,
    string SummaryAr,
    IReadOnlyList<string> LearnEn,
    IReadOnlyList<string> LearnAr,
    IReadOnlyList<string> RequirementsEn,
    IReadOnlyList<string> RequirementsAr,
    DemoVideoSource Source,
    IReadOnlyList<DemoSection> Sections)
{
    public string? LevelNoteEn { get; init; }
    public string? LevelNoteAr { get; init; }
    /// <summary>Attached to the last section; a course with a quiz is completed only after it is passed.</summary>
    public DemoQuiz? Quiz { get; init; }
    public string? FinalProjectEn { get; init; }
    public string? FinalProjectAr { get; init; }
    public bool SequentialLessons { get; init; }
    public DemoAnnouncement? Announcement { get; init; }

    public int LessonCount => Sections.Sum(s => s.Lessons.Count);
    public int TotalMinutes => Sections.Sum(s => s.Lessons.Sum(l => l.Seconds)) / 60;
}

/// <summary>
/// The twelve demo courses. Every lesson is a public YouTube video that allows embedding (checked through YouTube oEmbed on
/// 2026-12-05); the lessons are the first videos of each playlist, in playlist order. The channels' authors are credited on
/// each course page and are not presented as Madarik instructors.
/// </summary>
internal static class DemoCourses
{
    private static readonly DemoVideoSource Elzero = new("Elzero Web School", "Elzero Web School",
        "https://www.youtube.com/@ElzeroWebSchool", "");

    private static DemoVideoSource ElzeroPlaylist(string playlistUrl) => Elzero with { PlaylistUrl = playlistUrl };

    private static readonly DemoVideoSource Tarmeez = new("Tarmeez Academy", "أكاديمية ترميز", "https://www.youtube.com/@tarmeez", "");

    private static readonly DemoVideoSource Metigator = new("Metigator", "Metigator | عصام عبدالنبي", "https://www.youtube.com/@Metigator", "");

    public static readonly IReadOnlyList<DemoCourse> All =
    [
        new(
            Slug: "html-from-scratch",
            CategorySlug: "web-fundamentals",
            InstructorKey: DemoPeople.Sami,
            ThumbnailUrl: "/img/courses/html.svg",
            Price: 0m,
            IsPopular: true,
            Level: DemoLevel.Beginner,
            TitleEn: "HTML from Scratch",
            TitleAr: "HTML من الصفر",
            SummaryEn: "Start here if you have never written a web page. You will learn what HTML is, how the browser reads it, and how to structure a page with headings, paragraphs, comments and attributes. By the end you will have built and opened your first real page, and you will read other people's markup without guessing.",
            SummaryAr: "ابدأ من هنا إن لم تكتب صفحة ويب من قبل. ستعرف ما هي HTML وكيف يقرؤها المتصفح، وكيف تبني هيكل الصفحة بالعناوين والفقرات والتعليقات والخصائص. وفي نهاية الدورة تكون قد بنيت صفحتك الأولى وفتحتها في المتصفح، وصرت تقرأ شيفرة غيرك دون تخمين.",
            LearnEn:
            [
                "How the browser turns HTML elements into a page",
                "The skeleton of every page: doctype, html, head and body",
                "Headings and paragraphs, and when to use each",
                "Comments and attributes that keep markup easy to maintain",
                "How to check your markup and find its mistakes"
            ],
            LearnAr:
            [
                "كيف يحوّل المتصفح عناصر HTML إلى صفحة",
                "هيكل كل صفحة: doctype و html و head و body",
                "العناوين والفقرات، ومتى تستخدم كلاً منها",
                "التعليقات والخصائص التي تسهّل صيانة الشيفرة",
                "كيف تفحص الشيفرة وتكتشف أخطاءها"
            ],
            RequirementsEn: ["A computer with a modern browser and a free code editor such as VS Code", "No previous programming experience"],
            RequirementsAr: ["حاسوب عليه متصفح حديث ومحرر شيفرة مجاني مثل VS Code", "لا تحتاج إلى أي خبرة برمجية سابقة"],
            Source: ElzeroPlaylist("https://www.youtube.com/playlist?list=PLDoPjvoNmBAw_t_XWUFbBX-c9MafPk9ji"),
            Sections:
            [
                new("Getting started", "البداية",
                [
                    new("Introduction and what you need", "مقدمة وما تحتاجه للبدء", "6QAELgirvjs", 665),
                    new("Elements and the browser", "العناصر والمتصفح", "7LxA9qXUY5k", 255),
                    new("Your first project and first page", "مشروعك الأول وصفحتك الأولى", "QG5aEmS9Fu0", 544)
                ]),
                new("Page structure", "هيكل الصفحة",
                [
                    new("The head and nested elements", "قسم head والعناصر المتداخلة", "dVgTBEYCseU", 481),
                    new("Comments and when to use them", "التعليقات ومتى نستخدمها", "3lXuWHtm7PM", 293),
                    new("Doctype, standards mode and quirks mode", "Doctype ووضعا Standards و Quirks", "sBFemL2Mfj4", 208)
                ]),
                new("Text content", "المحتوى النصي",
                [
                    new("Headings and how to use them", "العناوين وطريقة استخدامها", "XxkX8wnRq3s", 366),
                    new("Syntax and testing your markup", "قواعد الكتابة واختبار الشيفرة", "S58smWj5Yn0", 292),
                    new("The paragraph element", "عنصر الفقرة", "Fpibp-291xQ", 248),
                    new("Element attributes", "خصائص العناصر", "nCpNsMgyzh4", 239)
                ])
            ])
        {
            Quiz = new("HTML basics check", "اختبار قصير: أساسيات HTML",
            [
                new("Which element holds the page title shown in the browser tab?", "أي عنصر يحمل عنوان الصفحة الذي يظهر في تبويب المتصفح؟",
                    "<h1>", "<title>", "<header>", "<meta>", 1),
                new("Which line puts the browser in standards mode?", "أي سطر يجعل المتصفح يعمل في وضع Standards؟",
                    "<html lang=\"ar\">", "<meta charset=\"utf-8\">", "<!DOCTYPE html>", "<!-- standards -->", 2),
                new("Which heading is the largest by default?", "أي العناوين هو الأكبر افتراضياً؟",
                    "<h1>", "<h6>", "<head>", "<heading>", 0),
                new("How do you write a comment in HTML?", "كيف تكتب تعليقاً في HTML؟",
                    "// comment", "/* comment */", "# comment", "<!-- comment -->", 3)
            ]),
            FinalProjectEn = "Build a one-page personal profile: a page title, three sections with headings and paragraphs, a comment above each section, and markup that passes the W3C validator. Push it to a GitHub repository and submit the link.",
            FinalProjectAr = "ابنِ صفحة تعريفية من صفحة واحدة: عنوان للصفحة، وثلاثة أقسام لكل منها عنوان وفقرات، وتعليق فوق كل قسم، وشيفرة تجتاز مدقق W3C. ارفعها إلى مستودع على GitHub وأرسل رابطه.",
            Announcement = new("أهلاً بك في الدورة / Welcome to the course",
                "ابدأ بالدروس بالترتيب، وجرّب كل مثال بنفسك في المحرر قبل أن تنتقل إلى الدرس التالي. في آخر الدورة اختبار قصير ومشروع نهائي، ويمكنك طرح أي سؤال تحت الدرس نفسه.\n\nStart with the lessons in order and try every example yourself in the editor before moving on. At the end there is a short quiz and a final project, and you can ask any question under the lesson itself.",
                IsPinned: true)
        },

        new(
            Slug: "css-basics",
            CategorySlug: "web-fundamentals",
            InstructorKey: DemoPeople.Sami,
            ThumbnailUrl: "/img/courses/css.svg",
            Price: 0m,
            IsPopular: false,
            Level: DemoLevel.Beginner,
            TitleEn: "CSS Basics: Styling Your First Pages",
            TitleAr: "أساسيات CSS: تنسيق صفحاتك الأولى",
            SummaryEn: "HTML gives a page its structure; CSS decides how it looks. This course takes you from your first style rule to a confident grasp of selectors, colours, borders, sizes and the box model, using the browser inspector to see exactly what each rule does. It is the natural next step after HTML from Scratch.",
            SummaryAr: "تعطي HTML الصفحةَ هيكلها، أما CSS فتحدد شكلها. تأخذك هذه الدورة من أول قاعدة تنسيق تكتبها إلى فهم واثق للمحددات والألوان والإطارات والأبعاد ونموذج الصندوق، مع أداة الفحص في المتصفح لترى أثر كل قاعدة بعينك. وهي الخطوة الطبيعية بعد دورة HTML من الصفر.",
            LearnEn:
            [
                "Linking a stylesheet and writing your first rules",
                "Targeting elements with ids and classes",
                "Colours, borders, width and height",
                "The box model: content, padding, border and margin",
                "Styling text and tables"
            ],
            LearnAr:
            [
                "ربط ملف التنسيق وكتابة أولى القواعد",
                "استهداف العناصر بالمعرّفات والأصناف",
                "الألوان والإطارات والعرض والارتفاع",
                "نموذج الصندوق: المحتوى والحشو والإطار والهامش",
                "تنسيق النصوص والجداول"
            ],
            RequirementsEn: ["Basic HTML: you can write a simple page with headings and paragraphs", "A modern browser and a code editor"],
            RequirementsAr: ["معرفة أساسية بـ HTML: أن تكتب صفحة بسيطة فيها عناوين وفقرات", "متصفح حديث ومحرر شيفرة"],
            Source: Tarmeez with { PlaylistUrl = "https://www.youtube.com/playlist?list=PLYyqC4bNbCIdES52srHE6xTiIgvgMkBWu" },
            Sections:
            [
                new("First steps", "الخطوات الأولى",
                [
                    new("Introduction: what CSS is and why it matters", "مقدمة: ما هي CSS وما فائدتها", "CHUbZQJBfpE", 407),
                    new("Getting started with CSS", "البدء في استخدام CSS", "QfN8_Trjai0", 465),
                    new("IDs and classes", "المعرّفات id والأصناف class", "Thh2_ulI2EY", 525)
                ]),
                new("Colours, borders and sizes", "الألوان والإطارات والأبعاد",
                [
                    new("The color property", "خاصية اللون color", "HZmBEhirFv0", 467),
                    new("The border property", "خاصية الإطار border", "mGeTos-OvLo", 543),
                    new("Height and width", "خاصيتا الطول والعرض", "ubC5M9GXfis", 450),
                    new("The browser code inspector", "أداة فحص الشيفرة في المتصفح", "rGMW-bjszME", 538)
                ]),
                new("Box model and text", "نموذج الصندوق والنصوص",
                [
                    new("The box model, margin and padding", "نموذج الصندوق و margin و padding", "oVvp8wN02L0", 359),
                    new("Text properties", "خصائص النص", "YEwnODAxu_w", 623),
                    new("Table properties", "خصائص الجداول", "89ANSb6TxGc", 591)
                ])
            ]),

        new(
            Slug: "javascript-first-steps",
            CategorySlug: "frontend-development",
            InstructorKey: DemoPeople.Reem,
            ThumbnailUrl: "/img/courses/javascript.svg",
            Price: 0m,
            IsPopular: true,
            Level: DemoLevel.Beginner,
            TitleEn: "JavaScript: First Steps",
            TitleAr: "جافاسكريبت: الخطوات الأولى",
            SummaryEn: "JavaScript is the language that makes web pages respond to people. This course starts slowly and on purpose: how to set up your tools, where the code lives, how to print and inspect values in the console, and what data types the language has. You will finish ready for variables, conditions and functions.",
            SummaryAr: "جافاسكريبت هي اللغة التي تجعل صفحات الويب تتفاعل مع من يستخدمها. تبدأ هذه الدورة بهدوء وعن قصد: كيف تجهّز أدواتك، وأين تضع الشيفرة، وكيف تطبع القيم وتفحصها في الـ console، وما أنواع البيانات في اللغة. وتنتهي منها مستعداً للمتغيرات والشروط والدوال.",
            LearnEn:
            [
                "Setting up an editor and the Chrome developer tools",
                "Where JavaScript goes in a page, and why the order matters",
                "Writing output to the page and to the console",
                "What ECMAScript is and how the language evolves",
                "Data types and the typeof operator"
            ],
            LearnAr:
            [
                "تجهيز المحرر وأدوات المطوّر في Chrome",
                "أين تُكتب جافاسكريبت في الصفحة، ولماذا يهم الترتيب",
                "إخراج النتائج إلى الصفحة وإلى الـ console",
                "ما هي ECMAScript وكيف تتطور اللغة",
                "أنواع البيانات والمعامل typeof"
            ],
            RequirementsEn: ["Basic HTML", "Curiosity and patience: the first lessons are about habits as much as code"],
            RequirementsAr: ["أساسيات HTML", "فضول وصبر، فالدروس الأولى عن العادات بقدر ما هي عن الشيفرة"],
            Source: ElzeroPlaylist("https://www.youtube.com/playlist?list=PLDoPjvoNmBAx3kiplQR_oeDqLDBUDYwVv"),
            Sections:
            [
                new("Before you write code", "قبل أن تكتب الشيفرة",
                [
                    new("Introduction: what is JavaScript?", "مقدمة: ما هي جافاسكريبت؟", "GM6dQBmc-Xg", 541),
                    new("How to study this course", "كيف تدرس هذه الدورة", "MAauLwSHO6Y", 446),
                    new("Setting up the environment and tools", "تجهيز بيئة العمل والأدوات", "5wAtDN_CLgI", 389),
                    new("Working with Chrome developer tools", "العمل مع أدوات المطوّر في Chrome", "ig_1bvufUPo", 334)
                ]),
                new("Your first lines", "أسطرك الأولى",
                [
                    new("Where to put the code", "أين نضع الشيفرة", "XQCG-zf71Mk", 285),
                    new("Comments and bad practices", "التعليقات والممارسات السيئة", "x6kJMXxqmNo", 267),
                    new("Output to the screen", "الإخراج على الشاشة", "FYRypqj4Epw", 392),
                    new("Console methods, styling and Web APIs", "دوال console والتنسيق وواجهات الويب", "g0SBnmqOvgQ", 379)
                ]),
                new("The language underneath", "اللغة من الداخل",
                [
                    new("What is ECMAScript?", "ما هي ECMAScript؟", "6RLo08fmGXg", 401),
                    new("Data types and the typeof operator", "أنواع البيانات والمعامل typeof", "WaMYDuohE1A", 613)
                ])
            ])
        {
            Quiz = new("JavaScript basics check", "اختبار قصير: أساسيات جافاسكريبت",
            [
                new("What does typeof \"5\" return?", "ماذا يُرجع typeof \"5\"؟",
                    "\"number\"", "\"string\"", "\"text\"", "\"undefined\"", 1),
                new("Which call prints a message to the browser console?", "أي استدعاء يطبع رسالة في الـ console في المتصفح؟",
                    "print(\"hi\")", "document.console(\"hi\")", "console.log(\"hi\")", "alert.log(\"hi\")", 2),
                new("What does typeof null return?", "ماذا يُرجع typeof null؟",
                    "\"object\"", "\"null\"", "\"undefined\"", "\"number\"", 0)
            ]),
            Announcement = new("نصيحة قبل القسم الثالث / A tip before section three",
                "قبل درس أنواع البيانات، افتح أدوات المطوّر واكتب typeof على عشر قيم مختلفة من اختيارك. ستفهم الدرس أسرع بكثير.\n\nBefore the data types lesson, open the developer tools and run typeof on ten different values of your choice. The lesson will make sense much faster.",
                IsPinned: false)
        },

        new(
            Slug: "git-and-github-for-beginners",
            CategorySlug: "developer-tools",
            InstructorKey: DemoPeople.Hala,
            ThumbnailUrl: "/img/courses/git.svg",
            Price: 0m,
            IsPopular: true,
            Level: DemoLevel.Beginner,
            TitleEn: "Git and GitHub for Beginners",
            TitleAr: "Git و GitHub للمبتدئين",
            SummaryEn: "Every team you join will expect you to use Git. This course explains what version control is, installs Git, and walks through the everyday cycle of changing files, staging them and committing, reading the history, ignoring files that should not be shared, and finally publishing your project on GitHub.",
            SummaryAr: "كل فريق ستنضم إليه سيتوقع منك أن تستخدم Git. تشرح هذه الدورة معنى إدارة النسخ، ثم تثبّت Git، وتمرّ بك على خطوات العمل اليومية: تعديل الملفات ثم تجهيزها ثم حفظها في commit، وقراءة تاريخ المستودع، وتجاهل الملفات التي لا ينبغي مشاركتها، وأخيراً نشر مشروعك على GitHub.",
            LearnEn:
            [
                "What a repository is and how Git records changes",
                "The three states of a file: modified, staged and committed",
                "Reading the history of a project",
                "Keeping secrets and build files out with .gitignore",
                "Pushing a project to GitHub"
            ],
            LearnAr:
            [
                "ما هو المستودع وكيف يسجّل Git التغييرات",
                "حالات الملف الثلاث: معدَّل ومجهَّز ومحفوظ",
                "قراءة تاريخ المشروع",
                "إبعاد الأسرار وملفات البناء بملف .gitignore",
                "رفع مشروع إلى GitHub"
            ],
            RequirementsEn: ["Comfort with opening a terminal and typing a command", "No programming experience needed"],
            RequirementsAr: ["أن تكون مرتاحاً لفتح الطرفية وكتابة أمر فيها", "لا تحتاج إلى خبرة برمجية"],
            Source: Tarmeez with { PlaylistUrl = "https://www.youtube.com/playlist?list=PLYyqC4bNbCIeCHLTRtwdLpQvle_zIavZ-" },
            Sections:
            [
                new("Git basics", "أساسيات Git",
                [
                    new("Introduction: what is Git?", "مقدمة: ما هو Git؟", "Z6C35WqawGs", 646),
                    new("Installing Git", "تثبيت Git", "_QziOpTXQyc", 461),
                    new("Creating a repository and starting with Git", "إنشاء مستودع والبدء باستخدام Git", "R5BuDWHrdwY", 687),
                    new("The states of files in a repository", "حالات الملفات في المستودع", "pxkg4qr0Qlc", 349)
                ]),
                new("Everyday work", "العمل اليومي",
                [
                    new("Practising the basic commands", "تطبيق عملي على الأوامر الأساسية", "yhGxHiKx76M", 621),
                    new("Repository history", "تاريخ المستودع", "BATgcvqZOVM", 546),
                    new("Ignoring files with .gitignore", "تجاهل الملفات باستخدام .gitignore", "3dnC85b7CTQ", 562),
                    new("Ignoring files Git already follows", "تجاهل ملفات يتابعها Git من قبل", "db5MKKW20cs", 313)
                ]),
                new("GitHub", "GitHub",
                [
                    new("What is GitHub, and how is it different from Git?", "ما هو GitHub وما الفرق بينه وبين Git؟", "UCKX5f3vXzw", 654),
                    new("Pushing your project to GitHub", "رفع مشروعك إلى GitHub", "8AsB-o0H-Qg", 685)
                ])
            ])
        {
            Quiz = new("Git basics check", "اختبار قصير: أساسيات Git",
            [
                new("Which command stages changes for the next commit?", "أي أمر يجهّز التغييرات للـ commit التالي؟",
                    "git commit", "git add", "git push", "git init", 1),
                new("Which command shows the history of a repository?", "أي أمر يعرض تاريخ المستودع؟",
                    "git status", "git show-all", "git history", "git log", 3),
                new("Which file tells Git which files to ignore?", "أي ملف يخبر Git بالملفات التي يتجاهلها؟",
                    ".gitignore", ".gitkeep", ".gitconfig", "ignore.txt", 0)
            ])
        },

        new(
            Slug: "python-for-beginners",
            CategorySlug: "programming-fundamentals",
            InstructorKey: DemoPeople.Yousef,
            ThumbnailUrl: "/img/courses/python.svg",
            Price: 0m,
            IsPopular: true,
            Level: DemoLevel.Beginner,
            TitleEn: "Python for Beginners",
            TitleAr: "بايثون للمبتدئين",
            SummaryEn: "Python reads almost like plain English, which makes it one of the kindest first languages. This course answers the common questions first, installs Python and PyCharm, and then has you writing and running real programs that work with variables, text, numbers and input from the keyboard.",
            SummaryAr: "تُقرأ بايثون كأنها لغة إنجليزية بسيطة، ولهذا هي من ألطف اللغات لمن يبدأ. تجيب هذه الدورة أولاً عن الأسئلة الشائعة، ثم تثبّت بايثون و PyCharm، وبعدها تكتب برامج حقيقية وتشغّلها، تتعامل فيها مع المتغيرات والنصوص والأرقام ومدخلات لوحة المفاتيح.",
            LearnEn:
            [
                "Why Python, and what people build with it",
                "Installing Python and the PyCharm editor",
                "Writing and running your first program",
                "Variables, strings and numbers",
                "Reading input from the user"
            ],
            LearnAr:
            [
                "لماذا بايثون، وماذا يبني الناس بها",
                "تثبيت بايثون ومحرر PyCharm",
                "كتابة برنامجك الأول وتشغيله",
                "المتغيرات والنصوص والأرقام",
                "استقبال المدخلات من المستخدم"
            ],
            RequirementsEn: ["A computer running Windows, macOS or Linux", "No previous programming experience"],
            RequirementsAr: ["حاسوب يعمل بنظام Windows أو macOS أو Linux", "لا تحتاج إلى خبرة برمجية سابقة"],
            Source: new("Codezilla", "Codezilla", "https://www.youtube.com/@Codezilla",
                "https://www.youtube.com/playlist?list=PLuXY3ddo_8nzrO74UeZQVZOb5-wIS6krJ"),
            Sections:
            [
                new("Getting ready", "الاستعداد",
                [
                    new("Why learn Python?", "لماذا تتعلم بايثون؟", "h3VCQjyaLws", 422),
                    new("Course introduction and common questions", "مقدمة الدورة وإجابات الأسئلة الشائعة", "t-bCLbmgesI", 864),
                    new("Installing Python", "تثبيت بايثون", "WTRKeSoynKI", 485),
                    new("Installing PyCharm", "تثبيت PyCharm", "SMyzYOPGeD8", 174)
                ]),
                new("First programs", "البرامج الأولى",
                [
                    new("Your first line of Python", "أول سطر برمجي في بايثون", "oMMW_Cx0qW8", 97),
                    new("Building your first program", "بناء برنامجك الأول", "Vl1mHJMrEnk", 181)
                ]),
                new("Working with data", "التعامل مع البيانات",
                [
                    new("Variables", "المتغيرات", "gQxch0k9B0E", 630),
                    new("Strings", "النصوص (Strings)", "5O_m0IGwQLw", 633),
                    new("Numbers", "الأرقام", "HjfiVp0L3LI", 335),
                    new("Reading user input", "استقبال مدخلات المستخدم", "bWE45B_O9Lk", 208)
                ])
            ]),

        new(
            Slug: "csharp-fundamentals",
            CategorySlug: "programming-fundamentals",
            InstructorKey: DemoPeople.Omar,
            ThumbnailUrl: "/img/courses/csharp.svg",
            Price: 0m,
            IsPopular: false,
            Level: DemoLevel.Beginner,
            TitleEn: "C# Fundamentals",
            TitleAr: "أساسيات لغة C#",
            SummaryEn: "A thorough start in C# and .NET for people who want to understand what happens under the hood, not just copy code. The lessons are long and detailed: solutions and projects, variables, logical operators, arrays, expressions and type conversion, then the first steps into object-oriented programming with fields, constants and methods.",
            SummaryAr: "بداية متأنية في C# و.NET لمن يريد أن يفهم ما يجري خلف الشيفرة لا أن ينسخها فقط. الدروس طويلة ومفصلة: الحلول والمشاريع، والمتغيرات، والمعاملات المنطقية، والمصفوفات، والتعبيرات، والتحويل بين الأنواع، ثم الخطوات الأولى في البرمجة الكائنية مع الحقول والثوابت والدوال.",
            LearnEn:
            [
                "How a .NET solution and its projects fit together",
                "Variables, scope and value types",
                "Boolean logic and operators",
                "Arrays, expressions and type conversion",
                "Fields, constants and methods in classes"
            ],
            LearnAr:
            [
                "كيف يترابط الـ Solution ومشاريعه في .NET",
                "المتغيرات ونطاقها وأنواع القيم",
                "المنطق البولياني والمعاملات",
                "المصفوفات والتعبيرات والتحويل بين الأنواع",
                "الحقول والثوابت والدوال داخل الأصناف"
            ],
            RequirementsEn: ["Any earlier contact with programming helps, but it is not required", "Visual Studio, or VS Code with the .NET SDK"],
            RequirementsAr: ["أي تجربة سابقة في البرمجة تفيد، لكنها ليست شرطاً", "Visual Studio، أو VS Code مع .NET SDK"],
            Source: Metigator with { PlaylistUrl = "https://www.youtube.com/playlist?list=PL4n1Qos4Tb6SWPbJNpiznp-Ok4A8J_23l" },
            Sections:
            [
                new("The platform", "المنصة",
                [
                    new("Course trailer", "تعريف بالدورة", "P1j1PI0YL-M", 47),
                    new("Introduction to C# and .NET", "مقدمة إلى C# و.NET", "TxaZYXtZWCM", 1764),
                    new("Solutions and projects", "الحلول والمشاريع (Solution و Project)", "t2aMZFzV3jI", 2324)
                ]),
                new("Language basics", "أساسيات اللغة",
                [
                    new("Variables", "المتغيرات", "j87UkenRf7k", 1666),
                    new("Boolean types and logical operators", "النوع المنطقي والمعاملات المنطقية", "D9VD0mn6mss", 2158),
                    new("Arrays", "المصفوفات", "XTB3V6R1L-c", 1462),
                    new("Expressions", "التعبيرات", "eOqTJWuCXho", 4272),
                    new("Casting and type conversion", "التحويل بين الأنواع", "ByIQf4VS2d4", 3198)
                ]),
                new("Object-oriented programming", "البرمجة الكائنية",
                [
                    new("OOP: fields and constants", "البرمجة الكائنية: الحقول والثوابت", "LEhv_owDo0o", 2565),
                    new("OOP: methods", "البرمجة الكائنية: الدوال", "GkmlPDc_5Dc", 3639)
                ])
            ])
        {
            LevelNoteEn = "Most lessons run between half an hour and an hour; plan for one lesson per sitting.",
            LevelNoteAr = "أغلب الدروس بين نصف ساعة وساعة، فخطّط لدرس واحد في كل جلسة."
        },

        new(
            Slug: "aspnet-core-mvc-fundamentals",
            CategorySlug: "backend-development",
            InstructorKey: DemoPeople.Omar,
            ThumbnailUrl: "/img/courses/aspnet-mvc.svg",
            Price: 49m,
            IsPopular: true,
            Level: DemoLevel.Intermediate,
            TitleEn: "ASP.NET Core MVC Fundamentals",
            TitleAr: "أساسيات ASP.NET Core MVC",
            SummaryEn: "Before writing a controller, it helps to know what .NET is and where MVC fits. This course opens with short lessons on the .NET platform, its versions and the move from .NET Framework to .NET Core, then explains the Model-View-Controller pattern, the structure of a new MVC project, URIs and conventional routing.",
            SummaryAr: "قبل أن تكتب أول controller يفيدك أن تعرف ما هي .NET وأين يقع نمط MVC منها. تبدأ هذه الدورة بدروس قصيرة عن منصة .NET وإصداراتها والانتقال من .NET Framework إلى .NET Core، ثم تشرح نمط Model-View-Controller، وهيكل مشروع MVC جديد، والـ URI، والتوجيه التقليدي.",
            LearnEn:
            [
                "What .NET is, and the difference between .NET Framework and .NET Core",
                "The Model-View-Controller pattern and why it separates concerns",
                "Every folder and file in a new MVC project",
                "How URIs reach controllers and actions through conventional routing"
            ],
            LearnAr:
            [
                "ما هي .NET، والفرق بين .NET Framework و.NET Core",
                "نمط Model-View-Controller ولماذا يفصل المسؤوليات",
                "كل مجلد وملف في مشروع MVC جديد",
                "كيف تصل الروابط إلى الـ controllers والـ actions عبر التوجيه التقليدي"
            ],
            RequirementsEn: ["C# basics: classes, methods and variables (see C# Fundamentals)", "HTML basics"],
            RequirementsAr: ["أساسيات C#: الأصناف والدوال والمتغيرات (راجع دورة أساسيات لغة C#)", "أساسيات HTML"],
            Source: new("DevCreed", "DevCreed | محمد الهلالي", "https://www.youtube.com/@DevCreed",
                "https://www.youtube.com/playlist?list=PL62tSREI9C-fqCIAWwBAfhoucD82mSOXp"),
            Sections:
            [
                new(".NET background", "خلفية عن .NET",
                [
                    new("Introduction", "مقدمة", "QPjp7kXvGsg", 86),
                    new("Prerequisites", "المتطلبات المسبقة", "7Pu33NHKsBE", 344),
                    new("What is .NET?", "ما هي .NET؟", "ch-opNMzOew", 176),
                    new("Why .NET?", "لماذا .NET؟", "LoFPbOnE4W4", 227),
                    new(".NET Core vs .NET Framework", "الفرق بين .NET Core و.NET Framework", "9s-KU5VkqIQ", 267),
                    new(".NET versions", "إصدارات .NET", "eMIfZSSPjgI", 263)
                ]),
                new("MVC basics", "أساسيات MVC",
                [
                    new("What is MVC?", "ما هو نمط MVC؟", "FYzxohYkKkU", 801),
                    new("MVC project structure", "هيكل مشروع MVC", "gR5qjK_DaxQ", 1764)
                ]),
                new("Routing", "التوجيه",
                [
                    new("What is a URI?", "ما هو الـ URI؟", "0Ihw4xDca3U", 427),
                    new("Conventional routing", "التوجيه التقليدي (Conventional Routing)", "cTNDITVfJsA", 735)
                ])
            ])
        {
            FinalProjectEn = "Create a new ASP.NET Core MVC project with two controllers, Home and Books, a view for each action, and a conventional route that serves /books/details/{id}. Push it to GitHub and explain in the README how a request travels from the address to the page.",
            FinalProjectAr = "أنشئ مشروع ASP.NET Core MVC جديداً فيه controller اسمه Home وآخر اسمه Books، مع view لكل action، وقاعدة توجيه تقليدية تخدم الرابط /books/details/{id}. ارفعه إلى GitHub واشرح في ملف README كيف يصل الطلب من الرابط إلى الصفحة.\n\nI review submitted final projects once a week, usually on Thursday. Make sure the repository is public and that the README explains how a request travels from the URL to the page.",
            Announcement = new("موعد مراجعة المشاريع النهائية / When final projects are reviewed",
                "أراجع المشاريع النهائية المرسلة مرة كل أسبوع، عادة يوم الخميس. تأكد أن المستودع عام وأن ملف README يشرح كيف يصل الطلب من الرابط إلى الصفحة.",
                IsPinned: true)
        },

        new(
            Slug: "databases-with-sql-server",
            CategorySlug: "databases",
            InstructorKey: DemoPeople.Omar,
            ThumbnailUrl: "/img/courses/sql-server.svg",
            Price: 35m,
            IsPopular: false,
            Level: DemoLevel.Beginner,
            TitleEn: "Databases with SQL Server",
            TitleAr: "قواعد البيانات مع SQL Server",
            SummaryEn: "Most applications are only as good as the data underneath them. This course starts with what a database is and how to design tables through normalization, then moves to writing SQL to insert, update and query data, speeding queries up with indexes, packaging logic in procedures, functions and views, and keeping a database safe with backups.",
            SummaryAr: "أغلب التطبيقات لا تكون أفضل من البيانات التي تقوم عليها. تبدأ هذه الدورة بمعنى قاعدة البيانات وكيف تصمم جداولها بالتطبيع، ثم تنتقل إلى كتابة SQL لإضافة البيانات وتعديلها والاستعلام عنها، وتسريع الاستعلامات بالفهارس، وتجميع المنطق في الإجراءات المخزنة والدوال وطرق العرض، وحماية القاعدة بالنسخ الاحتياطي.",
            LearnEn:
            [
                "Relational concepts: tables, keys and relationships",
                "Normalization from 1NF to BCNF",
                "INSERT, UPDATE, DELETE and SELECT with filtering and sorting",
                "Indexes and how they change query speed",
                "Stored procedures, functions, views, backup and restore"
            ],
            LearnAr:
            [
                "مفاهيم قواعد البيانات العلائقية: الجداول والمفاتيح والعلاقات",
                "التطبيع من 1NF إلى BCNF",
                "أوامر INSERT و UPDATE و DELETE و SELECT مع التصفية والترتيب",
                "الفهارس وأثرها في سرعة الاستعلام",
                "الإجراءات المخزنة والدوال وطرق العرض والنسخ الاحتياطي والاستعادة"
            ],
            RequirementsEn: ["SQL Server Developer or Express edition (both free) and SQL Server Management Studio", "No database experience needed"],
            RequirementsAr: ["إصدار Developer أو Express من SQL Server (كلاهما مجاني) مع SQL Server Management Studio", "لا تحتاج إلى خبرة سابقة بقواعد البيانات"],
            Source: Metigator with { PlaylistUrl = "https://www.youtube.com/playlist?list=PL4n1Qos4Tb6RP_OovpgjoHLkCVaYFy-aj" },
            Sections:
            [
                new("Foundations", "الأساسيات",
                [
                    new("Course trailer", "تعريف بالدورة", "QO8DtgX5pnU", 40),
                    new("Introduction to databases", "مقدمة إلى قواعد البيانات", "gm12_NaDAug", 1749),
                    new("Normalization", "تطبيع قواعد البيانات (Normalization)", "0Jps8KJSjy4", 5598)
                ]),
                new("Writing SQL", "كتابة SQL",
                [
                    new("Data manipulation language (DML)", "لغة معالجة البيانات DML", "KZdqZJwsnRw", 4846),
                    new("Indexes", "الفهارس (Indexes)", "F3jRzYhjW7k", 3182),
                    new("Procedures, functions and views", "الإجراءات المخزنة والدوال وطرق العرض", "0BIobGZlkRg", 3780)
                ]),
                new("Running a database", "إدارة قاعدة البيانات",
                [
                    new("Managing your database: backup and restore", "إدارة قاعدة البيانات: النسخ الاحتياطي والاستعادة", "9mcm2-B8Jf0", 5064),
                    new("Mastering queries", "إتقان الاستعلامات", "oSLeuvYxK_Y", 5907)
                ])
            ])
        {
            LevelNoteEn = "Most lessons last over an hour; take notes and pause often.",
            LevelNoteAr = "أغلب الدروس تتجاوز الساعة، فدوّن ملاحظاتك وتوقف كثيراً.",
            Quiz = new("SQL basics check", "اختبار قصير: أساسيات SQL",
            [
                new("Which statement adds new rows to a table?", "أي أمر يضيف صفوفاً جديدة إلى جدول؟",
                    "SELECT", "UPDATE", "INSERT", "ALTER", 2),
                new("Which clause keeps only the rows that match a condition?", "أي جزء من الاستعلام يُبقي الصفوف التي تحقق شرطاً فقط؟",
                    "WHERE", "ORDER BY", "GROUP BY", "FROM", 0),
                new("Which normal form removes repeating groups?", "أي صيغة عادية تزيل المجموعات المتكررة؟",
                    "BCNF", "1NF", "2NF", "3NF", 1)
            ]),
            Announcement = new("قبل درس الفهارس / Before the indexes lesson",
                "جهّز قاعدة بيانات تجريبية فيها جدول بعشرات الآلاف من الصفوف قبل درس الفهارس، حتى ترى فرق السرعة بعينك لا بالأرقام فقط.\n\nBefore the indexes lesson, set up a test database with a table of tens of thousands of rows, so you see the speed difference for yourself, not only in numbers.",
                IsPinned: false)
        },

        new(
            Slug: "tailwind-css-essentials",
            CategorySlug: "web-fundamentals",
            InstructorKey: DemoPeople.Sami,
            ThumbnailUrl: "/img/courses/tailwind.svg",
            Price: 0m,
            IsPopular: false,
            Level: DemoLevel.Intermediate,
            TitleEn: "Tailwind CSS Essentials",
            TitleAr: "أساسيات Tailwind CSS",
            SummaryEn: "Tailwind CSS lets you style a page by composing small utility classes right in your markup instead of writing a separate stylesheet for everything. This course shows two ways to install it, with the CDN and with Vite, then covers typography, colours, spacing and Flexbox, the tools you will use on almost every page.",
            SummaryAr: "تتيح لك Tailwind CSS تنسيق الصفحة بتركيب أصناف صغيرة جاهزة داخل الشيفرة نفسها، بدلاً من كتابة ملف تنسيق منفصل لكل شيء. تعرض هذه الدورة طريقتين لتثبيتها، عبر CDN وعبر Vite، ثم تشرح الخطوط والألوان والتباعد و Flexbox، وهي الأدوات التي ستحتاجها في كل صفحة تقريباً.",
            LearnEn:
            [
                "What utility-first CSS means and when it helps",
                "Installing Tailwind with the CDN and with Vite",
                "Typography and colour utilities",
                "Margin, padding and the spacing scale",
                "Building layouts with Flexbox utilities"
            ],
            LearnAr:
            [
                "ما معنى CSS القائمة على الأصناف الجاهزة ومتى تفيد",
                "تثبيت Tailwind عبر CDN وعبر Vite",
                "أصناف الخطوط والألوان",
                "الهوامش والحشو ومقياس التباعد",
                "بناء التخطيطات بأصناف Flexbox"
            ],
            RequirementsEn: ["Comfortable with HTML and basic CSS", "Node.js installed, for the Vite lesson"],
            RequirementsAr: ["إلمام جيد بـ HTML وأساسيات CSS", "Node.js مثبّت على جهازك، لدرس Vite"],
            Source: new("Ghaiath Al trabulsi", "Ghaiath Al trabulsi غياث الطرابلسي", "https://www.youtube.com/@ghaiath-altrabulsi",
                "https://www.youtube.com/playlist?list=PLv1t12LsMaf3_HjkiUd-tsG4mIAjuwAnN"),
            Sections:
            [
                new("Setup", "التثبيت",
                [
                    new("Introduction to Tailwind CSS", "مقدمة عن Tailwind CSS", "5SlR9KcklMk", 745),
                    new("Installing Tailwind with the CDN", "تثبيت Tailwind عبر CDN", "5ndfv-2ZnZk", 703),
                    new("Installing Tailwind with Vite", "تثبيت Tailwind باستخدام Vite", "pt5PygJjK7c", 1143)
                ]),
                new("Text and colour", "النصوص والألوان",
                [
                    new("Typography, part 1", "الكتابة والخطوط (الجزء 1)", "zT3F1G6HvZw", 535),
                    new("Typography, part 2", "الكتابة والخطوط (الجزء 2)", "kMeJIMnzu_c", 454),
                    new("Colours", "الألوان", "GeK9zCrTsuc", 403)
                ]),
                new("Spacing and layout", "التباعد والتخطيط",
                [
                    new("Spacing, part 1", "التباعد (الجزء 1)", "OYLZfBq7N1E", 482),
                    new("Spacing, part 2", "التباعد (الجزء 2)", "p-rj2EM9YjM", 395),
                    new("Flexbox, part 1", "Flexbox (الجزء 1)", "Vv3elD8OFfc", 388),
                    new("Flexbox, part 2", "Flexbox (الجزء 2)", "Zsg_hGgbWjs", 389)
                ])
            ]),

        new(
            Slug: "getting-started-with-react",
            CategorySlug: "frontend-development",
            InstructorKey: DemoPeople.Reem,
            ThumbnailUrl: "/img/courses/react.svg",
            Price: 39m,
            IsPopular: true,
            Level: DemoLevel.Intermediate,
            TitleEn: "Getting Started with React",
            TitleAr: "البداية مع React",
            SummaryEn: "React is one of the most widely used libraries for building user interfaces. This course sets up a development environment, creates your first React app and explains its packages and folder structure, then introduces JSX and components, the two ideas everything else in React is built on. You will leave able to split any interface into small components.",
            SummaryAr: "React هي المكتبة الأوسع استخداماً لبناء واجهات المستخدم. تجهّز هذه الدورة بيئة التطوير، وتنشئ معك تطبيق React الأول وتشرح حزمه وهيكل مجلداته، ثم تقدّم JSX والمكوّنات، وهما الفكرتان اللتان يقوم عليهما كل ما سواهما في React. وستخرج منها قادراً على تقسيم أي واجهة إلى مكوّنات صغيرة.",
            LearnEn:
            [
                "What to know before React, and what can wait",
                "Creating a React app and managing its packages",
                "Reading the project structure",
                "Writing JSX and embedding JavaScript in it",
                "Building components and splitting them into files"
            ],
            LearnAr:
            [
                "ما تحتاج معرفته قبل React وما يمكنه أن ينتظر",
                "إنشاء تطبيق React وإدارة حزمه",
                "قراءة هيكل المشروع",
                "كتابة JSX وتضمين جافاسكريبت فيها",
                "بناء المكوّنات وفصلها في ملفات"
            ],
            RequirementsEn: ["Modern JavaScript: functions, arrays, objects and modules", "Node.js and npm installed"],
            RequirementsAr: ["جافاسكريبت الحديثة: الدوال والمصفوفات والكائنات والوحدات", "Node.js و npm مثبّتان على جهازك"],
            Source: ElzeroPlaylist("https://www.youtube.com/playlist?list=PLOORLoXkJA58"),
            Sections:
            [
                new("Before React", "قبل React",
                [
                    new("Introduction to the course", "مقدمة الدورة", "PmZdQ4MiqwQ", 738),
                    new("What to know before you start", "ما تحتاج معرفته قبل البدء", "vXL-E4JLPj8", 340),
                    new("Setting up the development environment", "تجهيز بيئة التطوير", "EWfxlhtcqTE", 420)
                ]),
                new("Your first app", "تطبيقك الأول",
                [
                    new("Creating your first React app", "إنشاء تطبيق React الأول", "FaSRY19XOBY", 639),
                    new("Understanding and managing packages", "فهم الحزم وإدارتها", "oLkthLKyjIs", 374),
                    new("The project structure", "هيكل المشروع", "z-uPdD3w5h8", 413)
                ]),
                new("JSX and components", "JSX والمكوّنات",
                [
                    new("Introduction to JSX", "مقدمة إلى JSX", "97NdOeGCpfQ", 583),
                    new("JavaScript inside JSX", "جافاسكريبت داخل JSX", "X-uW8sMnBO8", 267),
                    new("Your first components", "البدء باستخدام المكوّنات", "QOOE1syC-7s", 422),
                    new("Splitting components into files", "فصل المكوّنات في ملفات", "KMBdcSgQ9og", 324)
                ])
            ]),

        new(
            Slug: "nodejs-your-first-server",
            CategorySlug: "backend-development",
            InstructorKey: DemoPeople.Hala,
            ThumbnailUrl: "/img/courses/nodejs.svg",
            Price: 29m,
            IsPopular: false,
            Level: DemoLevel.Intermediate,
            TitleEn: "Node.js: Your First Server",
            TitleAr: "Node.js: خادمك الأول",
            SummaryEn: "Node.js lets you run JavaScript on the server. The course opens with four short lessons that refresh the JavaScript you will need, then installs Node.js, explains modules, and builds a small web server step by step: answering requests, serving an HTML file and sending each address to the right response.",
            SummaryAr: "تتيح لك Node.js تشغيل جافاسكريبت على الخادم. تبدأ الدورة بأربعة دروس قصيرة تراجع فيها ما ستحتاجه من جافاسكريبت، ثم تثبّت Node.js وتشرح الوحدات البرمجية، وتبني خادم ويب صغيراً خطوة بخطوة: الرد على الطلبات، وتقديم ملف HTML، وتوجيه كل رابط إلى الرد المناسب له.",
            LearnEn:
            [
                "The JavaScript you need before Node.js",
                "Installing Node.js and running a script",
                "Modules: splitting code and sharing it",
                "Creating an HTTP server and serving HTML files",
                "Routing requests to the right response"
            ],
            LearnAr:
            [
                "ما تحتاجه من جافاسكريبت قبل Node.js",
                "تثبيت Node.js وتشغيل أول سكربت",
                "الوحدات البرمجية: تقسيم الشيفرة ومشاركتها",
                "إنشاء خادم HTTP وتقديم ملفات HTML",
                "توجيه الطلبات إلى الرد المناسب"
            ],
            RequirementsEn: ["Basic JavaScript (see JavaScript: First Steps)", "A terminal and a code editor"],
            RequirementsAr: ["أساسيات جافاسكريبت (راجع دورة جافاسكريبت: الخطوات الأولى)", "طرفية ومحرر شيفرة"],
            Source: new("Emam Academy", "أكاديمية إمام", "https://www.youtube.com/@emamacademy-9195",
                "https://www.youtube.com/playlist?list=PLGhZWewM_75LQf3KvHo6HHSclmDyDazl7"),
            Sections:
            [
                new("Introduction and a JavaScript refresher", "مقدمة ومراجعة لجافاسكريبت",
                [
                    new("Introduction", "المقدمة", "2jbaDlQqcoY", 1341),
                    new("JavaScript basics, part 1", "مبادئ جافاسكريبت (الجزء 1)", "UNyqGoqce8U", 773),
                    new("JavaScript basics, part 2", "مبادئ جافاسكريبت (الجزء 2)", "lQLjIkSrOtg", 708),
                    new("JavaScript basics, part 3", "مبادئ جافاسكريبت (الجزء 3)", "iU7cpFG5vTc", 776),
                    new("JavaScript basics, part 4", "مبادئ جافاسكريبت (الجزء 4)", "0QG63r25tfM", 642)
                ]),
                new("Node.js and modules", "Node.js والوحدات البرمجية",
                [
                    new("Installing Node.js", "تثبيت Node.js", "0F4OQnu1b30", 529),
                    new("Modules", "الوحدات البرمجية (Modules)", "m13KtpjtGZM", 1008)
                ]),
                new("Your first server", "خادمك الأول",
                [
                    new("A Node.js server", "خادم Node.js", "MnP-H1I-wWY", 846),
                    new("Reading an HTML file", "قراءة ملف HTML", "RlbXWyqCWiI", 513),
                    new("Routing, part 1", "التوجيه Routing (الجزء 1)", "wMIBmUsCziw", 471)
                ])
            ]),

        new(
            Slug: "data-structures-stacks-and-queues",
            CategorySlug: "algorithms-data-structures",
            InstructorKey: DemoPeople.Yousef,
            ThumbnailUrl: "/img/courses/data-structures.svg",
            Price: 45m,
            IsPopular: false,
            Level: DemoLevel.Advanced,
            TitleEn: "Data Structures: Stacks and Queues",
            TitleAr: "هياكل البيانات: المكدّس والطابور",
            SummaryEn: "Data structures are where programming starts to feel like engineering. This course explains how to measure an algorithm's cost, then builds a stack twice, on an array and on a linked list, uses it to check balanced brackets and evaluate expressions, and closes with simple and circular queues. The examples are written in C++.",
            SummaryAr: "في هياكل البيانات تبدأ البرمجة تشبه الهندسة. تشرح هذه الدورة كيف تقيس كلفة الخوارزمية، ثم تبني المكدّس مرتين، مرة على مصفوفة ومرة على قائمة مترابطة، وتستخدمه لفحص توازن الأقواس وحساب التعبيرات، وتختم بالطابور البسيط والدائري. الأمثلة مكتوبة بلغة C++.",
            LearnEn:
            [
                "Time complexity and Big-O notation",
                "Implementing a stack with an array and with a linked list",
                "Checking balanced brackets with a stack",
                "Evaluating expressions and converting infix to postfix",
                "Simple and circular queues"
            ],
            LearnAr:
            [
                "تعقيد الوقت وترميز Big-O",
                "بناء المكدّس بمصفوفة وبقائمة مترابطة",
                "فحص توازن الأقواس بالمكدّس",
                "حساب التعبيرات وتحويل Infix إلى Postfix",
                "الطابور البسيط والدائري"
            ],
            RequirementsEn: ["Comfort with one programming language, ideally C++: loops, functions and pointers", "Patience to trace code by hand on paper"],
            RequirementsAr: ["إتقان لغة برمجة واحدة، ويُفضَّل C++: الحلقات والدوال والمؤشرات", "صبر على تتبّع الشيفرة يدوياً على الورق"],
            Source: new("Adel Nasim", "Adel Nasim", "https://www.youtube.com/@AdelNasim",
                "https://www.youtube.com/playlist?list=PLCInYL3l2AajqOUW_2SwjWeMwf4vL4RSp"),
            Sections:
            [
                new("Foundations", "الأساسيات",
                [
                    new("Introduction", "مقدمة", "owCqVRbZlbg", 610),
                    new("Complexity", "تعقيد الخوارزميات", "sHhVsGQz9MI", 1083)
                ]),
                new("Stacks", "المكدّس",
                [
                    new("Introduction to stacks", "مقدمة إلى المكدّس (Stack)", "vdPNQzgBu_I", 425),
                    new("Implementing a stack", "بناء المكدّس", "N4o69Gqarhc", 1131),
                    new("A stack on a linked list, part 1", "مكدّس على قائمة مترابطة (الجزء 1)", "9BZlgbZFR_c", 475),
                    new("Implementing a linked stack", "بناء المكدّس المترابط", "XSm6MivqBrM", 866)
                ]),
                new("Stack applications", "تطبيقات المكدّس",
                [
                    new("Balanced brackets with a stack", "الأقواس المتوازنة باستخدام المكدّس", "PLvD3pHaWHQ", 628),
                    new("Evaluating expressions with a stack", "حساب التعبيرات باستخدام المكدّس", "Q4X7pZ5pyA4", 713),
                    new("Infix to postfix with a stack", "تحويل التعبير من Infix إلى Postfix", "xhcChs9jijM", 718)
                ]),
                new("Queues", "الطابور",
                [
                    new("Queues: simple and circular", "الطابور (Queue): البسيط والدائري", "8t_tzT52br8", 1681)
                ])
            ])
        {
            LevelNoteEn = "Lessons open in order, because each one builds on the one before it.",
            LevelNoteAr = "تُفتح الدروس بالترتيب، لأن كل درس يبني على ما قبله.",
            SequentialLessons = true
        }
    ];
}
