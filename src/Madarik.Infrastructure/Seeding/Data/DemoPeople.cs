namespace Madarik.Infrastructure.Seeding.Data;

internal sealed record DemoInstructor(
    string Key,
    string NameEn,
    string NameAr,
    string TitleEn,
    string TitleAr,
    string SummaryEn,
    string SummaryAr,
    string BioEn,
    string BioAr);

/// <summary>A review in one language, written under the name in that language.</summary>
internal sealed record DemoReview(int Rating, string Comment, bool InEnglish = false);

/// <summary>Lessons completed in playlist order, and the day the enrolment was made (days before the seed).</summary>
internal sealed record DemoEnrollment(string CourseSlug, int LessonsDone, int DaysAgo, DemoReview? Review = null);

internal sealed record DemoLearner(
    string Email,
    string NameEn,
    string NameAr,
    int JoinedDaysAgo,
    IReadOnlyList<DemoEnrollment> Enrollments);

internal sealed record DemoTestimonial(string NameEn, string NameAr, string QuoteEn, string QuoteAr);

internal sealed record DemoCoupon(string Code, int DiscountPercentage, int ValidForDays, int MaxUses);

/// <summary>
/// Fictional people for the Development demo. The instructors are Madarik staff who organise the courses; they are not the
/// authors of the videos (each course page credits the YouTube channel). Learner accounts use the reserved .test domain,
/// have no password and cannot sign in, so no real person is ever emailed.
/// </summary>
internal static class DemoPeople
{
    public const string Sami = "sami";
    public const string Reem = "reem";
    public const string Omar = "omar";
    public const string Hala = "hala";
    public const string Yousef = "yousef";

    /// <summary>The configured demo instructor account (Seed:InstructorEmail) owns this profile and its courses.</summary>
    public const string AccountInstructorKey = Omar;

    public static readonly IReadOnlyList<DemoInstructor> Instructors =
    [
        new(Sami, "Sami Al-Khatib", "سامي الخطيب",
            "Front-end Engineer", "مهندس واجهات أمامية",
            "Builds accessible, bilingual interfaces and has taught HTML and CSS to beginners for eight years.",
            "يبني واجهات بلغتين تراعي سهولة الوصول، ويعلّم HTML و CSS للمبتدئين منذ ثماني سنوات.",
            "Sami has spent most of his career on the front end of content sites and dashboards, with a soft spot for right-to-left layouts that work as well as their English twins. On Madarik he puts together the web fundamentals courses: he chooses clear video lessons from trusted Arabic channels, arranges them into sections, writes the quizzes and final projects, and answers questions in the course lounge.\n\nHis advice to every beginner: open the browser inspector early, and keep it open.",
            "قضى سامي معظم مسيرته في الواجهات الأمامية لمواقع المحتوى ولوحات التحكم، وله اهتمام خاص بالتخطيطات من اليمين إلى اليسار حين تعمل بالكفاءة نفسها التي تعمل بها نظيرتها الإنجليزية. في مَدارِك يُعدّ دورات أساسيات الويب: يختار دروس الفيديو الواضحة من قنوات عربية موثوقة، ويرتّبها في أقسام، ويكتب الاختبارات والمشاريع النهائية، ويجيب عن الأسئلة في غرفة نقاش الدورة.\n\nنصيحته لكل مبتدئ: افتح أداة الفحص في المتصفح مبكراً واتركها مفتوحة."),
        new(Reem, "Reem Al-Otaibi", "ريم العتيبي",
            "JavaScript and React Developer", "مطوّرة جافاسكريبت و React",
            "Front-end developer who builds React apps for a living and enjoys explaining the parts of JavaScript that confuse people.",
            "مطوّرة واجهات تبني تطبيقات React في عملها اليومي، وتحب شرح أجزاء جافاسكريبت التي تربك المتعلمين.",
            "Reem started as a self-taught developer, learning from YouTube playlists late at night, and now works on React applications used by thousands of people. She knows from experience how easy it is to get lost between videos, so her courses on Madarik add what is missing: a clear order, short checks after each section, and notes on what to practise before moving on.",
            "بدأت ريم مطوّرةً عصاميةً تتعلم من قوائم التشغيل على يوتيوب في ساعات الليل المتأخرة، وتعمل اليوم على تطبيقات React يستخدمها آلاف الناس. وتعرف من تجربتها كم يسهل أن يتوه المتعلم بين الفيديوهات، لذلك تضيف دوراتها في مَدارِك ما ينقص: ترتيباً واضحاً، واختبارات قصيرة بعد كل قسم، وملاحظات عمّا يجب التدرّب عليه قبل الانتقال."),
        new(Omar, "Omar Barakat", "عمر بركات",
            "Back-end .NET Engineer", "مهندس خوادم في .NET",
            "Designs ASP.NET Core services and SQL Server databases, and teaches the foundations that make them reliable.",
            "يصمم خدمات ASP.NET Core وقواعد بيانات SQL Server، ويعلّم الأساسيات التي تجعلها موثوقة.",
            "Omar has worked on back-end systems for clinics, schools and online stores, almost always with C#, ASP.NET Core and SQL Server. He believes most production problems start with a weak grasp of the basics, so his Madarik courses give the fundamentals their time before any framework. He chooses the lessons, writes the final projects and reviews the submitted repositories himself.",
            "عمل عمر على أنظمة خوادم لعيادات ومدارس ومتاجر إلكترونية، وغالباً بلغة C# و ASP.NET Core و SQL Server. ويرى أن أغلب مشكلات الإنتاج تبدأ من ضعف في الأساسيات، لذلك تمنح دوراته في مَدارِك الأساسيات وقتها قبل أي إطار عمل. يختار الدروس ويكتب المشاريع النهائية ويراجع المستودعات المرسلة بنفسه."),
        new(Hala, "Hala Mansour", "هالة منصور",
            "Back-end and DevOps Engineer", "مهندسة خوادم و DevOps",
            "Runs Node.js services in production and helps teams adopt Git habits that stay calm under pressure.",
            "تشغّل خدمات Node.js في بيئات الإنتاج، وتساعد الفرق على اعتماد عادات عمل مع Git تبقى هادئة تحت الضغط.",
            "Hala has spent ten years between servers, deployment pipelines and code reviews. She has seen what a lost commit or a password leaked into a repository costs a team, which is why her Git course gives real time to history and to .gitignore. On Madarik she organises the Node.js and Git courses and follows the learners' questions in both.",
            "أمضت هالة عشر سنوات بين الخوادم وخطوط النشر ومراجعات الشيفرة. ورأت كم يكلّف الفريقَ ضياعُ commit أو تسرّب كلمة مرور إلى مستودع، ولهذا تمنح دورتها عن Git وقتاً حقيقياً لتاريخ المستودع ولملف .gitignore. وفي مَدارِك تنظّم دورتي Node.js و Git وتتابع أسئلة المتعلمين فيهما."),
        new(Yousef, "Yousef Darwish", "يوسف درويش",
            "Software Engineer and Algorithms Mentor", "مهندس برمجيات ومرشد في الخوارزميات",
            "Software engineer who prepares learners for technical interviews and believes Python is the friendliest first language.",
            "مهندس برمجيات يهيّئ المتعلمين للمقابلات التقنية، ويرى أن بايثون ألطف لغة يبدأ بها المبتدئ.",
            "Yousef studied computer science, worked on search and recommendation systems, and has coached many junior developers through their first technical interviews. He likes to teach in two directions at once: Python for people writing their first program, and data structures for those ready to think about cost and memory. His courses on Madarik pair each idea with an exercise to solve on paper first.",
            "درس يوسف علوم الحاسوب وعمل على أنظمة البحث والتوصية، ورافق كثيراً من المطوّرين المبتدئين في مقابلاتهم التقنية الأولى. يحب أن يعلّم في اتجاهين معاً: بايثون لمن يكتب برنامجه الأول، وهياكل البيانات لمن صار مستعداً للتفكير في الكلفة والذاكرة. وتقرن دوراته في مَدارِك كل فكرة بتمرين يُحل على الورق أولاً.")
    ];

    public static readonly IReadOnlyList<DemoLearner> Learners =
    [
        new("mariam.saleh@madarik.test", "Mariam Saleh", "مريم صالح", 62,
        [
            new("html-from-scratch", 10, 40, new(5, "أول مرة أفهم لماذا نكتب doctype بدل أن أنسخه فقط. الدروس قصيرة ومرتبة، والمشروع النهائي جعلني أبني صفحة حقيقية بدل الاكتفاء بالمشاهدة.")),
            new("css-basics", 10, 30, new(5, "درس نموذج الصندوق وحده يستحق الدورة. كنت أضيف margin و padding عشوائياً حتى أرى النتيجة، والآن أعرف ما الذي أغيّره ولماذا.")),
            new("javascript-first-steps", 6, 18),
            new("tailwind-css-essentials", 4, 6)
        ]),
        new("khaled.alamin@madarik.test", "Khaled Al-Amin", "خالد الأمين", 58,
        [
            new("csharp-fundamentals", 10, 45, new(5, "الدروس طويلة فعلاً، لكنها من النوع الذي يُفهم مرة واحدة ولا يُنسى. شرح التحويل بين الأنواع والـ boxing كان أوضح من كل ما قرأته قبل ذلك.")),
            new("aspnet-core-mvc-fundamentals", 7, 25, new(4, "بداية جيدة جداً لفهم MVC وهيكل المشروع. تمنيت لو وصلت الدورة إلى قواعد البيانات، لكن المشروع النهائي عن التوجيه ثبّت الفكرة.")),
            new("databases-with-sql-server", 5, 20, new(5, "درس التطبيع وحده غيّر طريقة تصميمي للجداول في عملي. أنصح بتدوين الملاحظات لأن الدروس طويلة ومليئة بالتفاصيل."))
        ]),
        new("fatima.idrissi@madarik.test", "Fatima Zahra Idrissi", "فاطمة الزهراء الإدريسي", 50,
        [
            new("python-for-beginners", 10, 35, new(5, "كنت أظن أن البرمجة ليست لي. بدأت من التثبيت خطوة خطوة، وبعد أسبوع كتبت برنامجاً صغيراً يحسب مصاريفي الشهرية.")),
            new("data-structures-stacks-and-queues", 4, 12, new(4, "المحتوى ممتاز والأمثلة بلغة C++ واضحة، لكن الدورة تحتاج تركيزاً عالياً. فتح الدروس بالترتيب ساعدني على ألا أقفز قبل أن أفهم.")),
            new("git-and-github-for-beginners", 3, 3)
        ]),
        new("ahmed.nabil@madarik.test", "Ahmed Nabil", "أحمد نبيل", 41,
        [
            new("git-and-github-for-beginners", 8, 28, new(5, "أخيراً فهمت الفرق بين git add و git commit. ودرس .gitignore أنقذني من رفع ملف إعدادات فيه كلمات مرور.")),
            new("getting-started-with-react", 5, 14, new(5, "Clear and well paced. The JSX lessons finally made components click for me, and splitting them into files felt natural by the end.", InEnglish: true)),
            new("nodejs-your-first-server", 3, 5)
        ]),
        new("sara.alqahtani@madarik.test", "Sara Al-Qahtani", "سارة القحطاني", 66,
        [
            new("html-from-scratch", 9, 50, new(5, "I teach kids basic web skills and used this course to refresh my own HTML. Short lessons, a sensible order, and the quiz caught two things I had wrong for years.", InEnglish: true)),
            new("css-basics", 6, 22, new(4, "A good, practical introduction. I would have liked a lesson on Flexbox, but the inspector lesson alone changed how I debug layouts.", InEnglish: true)),
            new("getting-started-with-react", 2, 4)
        ]),
        new("anas.benali@madarik.test", "Anas Benali", "أنس بن علي", 33,
        [
            new("python-for-beginners", 7, 26, new(4, "شرح مبسط ومناسب جداً للمبتدئين. أتمنى إضافة تمارين أكثر بعد درس النصوص، لكن البداية كانت مشجعة.")),
            new("csharp-fundamentals", 4, 16),
            new("databases-with-sql-server", 3, 9)
        ]),
        new("huda.alrashid@madarik.test", "Huda Al-Rashid", "هدى الراشد", 47,
        [
            new("javascript-first-steps", 8, 33, new(5, "أعجبني أن الدورة لا تستعجل. درس أدوات المطوّر في Chrome وحده وفّر عليّ ساعات من التخمين.")),
            new("tailwind-css-essentials", 10, 21, new(5, "جربت Tailwind قبل ذلك وتركتها لأنني لم أفهم فكرتها. هنا فهمت لماذا نكتب الأصناف في الشيفرة، ودرسا Flexbox كانا ممتازين.")),
            new("git-and-github-for-beginners", 6, 10, new(4, "دورة عملية ومباشرة. كنت أفضّل لو كان درس رفع المشروع إلى GitHub أطول قليلاً."))
        ]),
        new("ibrahim.odeh@madarik.test", "Ibrahim Odeh", "إبراهيم عودة", 55,
        [
            new("aspnet-core-mvc-fundamentals", 10, 38, new(5, "أنهيت الدورة والمشروع النهائي، وصرت أقرأ أي مشروع MVC وأعرف أين أبحث عن كل شيء. والبداية عن .NET كانت مفيدة أكثر مما توقعت.")),
            new("nodejs-your-first-server", 6, 15, new(4, "دروس مراجعة جافاسكريبت في البداية مفيدة لمن نسي الأساسيات، وبناء الخادم خطوة خطوة كان أجمل جزء."))
        ])
    ];

    /// <summary>
    /// The configured demo student (Seed:StudentEmail): one finished course with a certificate, three in progress, one paid,
    /// and no review of their own so the review form is there to try. Most courses stay open for the checkout e2e test.
    /// </summary>
    public static readonly IReadOnlyList<DemoEnrollment> StudentEnrollments =
    [
        new("css-basics", 10, 34),
        new("javascript-first-steps", 6, 12),
        new("git-and-github-for-beginners", 3, 5),
        new("getting-started-with-react", 2, 2)
    ];

    public static readonly IReadOnlyList<DemoTestimonial> Testimonials =
    [
        new("Fatima Zahra Idrissi", "فاطمة الزهراء الإدريسي",
            "I opened the Python course thinking programming was not for me. Two weeks later I had a small program that adds up my monthly spending, and I was already looking for the next project.",
            "فتحت دورة بايثون وأنا أظن أن البرمجة ليست لي. بعد أسبوعين كان عندي برنامج صغير يحسب مصاريفي الشهرية، وصرت أبحث عن المشروع التالي."),
        new("Khaled Al-Amin", "خالد الأمين",
            "What I value most is the order. The same videos are online, but here they come in sections with a quiz or a project at the end, so I always know my next step.",
            "أكثر ما أقدّره هو الترتيب. الفيديوهات نفسها موجودة على الإنترنت، لكنها هنا مقسّمة إلى أقسام في آخرها اختبار أو مشروع، فأعرف دائماً خطوتي التالية."),
        new("Huda Al-Rashid", "هدى الراشد",
            "The notes I pin to a moment in a lesson are what I review before interviews. Going back to minute 06:12 beats searching through an hour of video.",
            "الملاحظات التي أثبّتها على لحظة في الدرس هي ما أراجعه قبل المقابلات. الرجوع إلى الدقيقة 06:12 أسهل بكثير من البحث في ساعة كاملة من الفيديو."),
        new("Ibrahim Odeh", "إبراهيم عودة",
            "My final project came back with comments on routing that I still use at work. The certificate has a link anyone can verify, and my manager actually checked it.",
            "عاد إليّ مشروعي النهائي بتعليقات عن التوجيه ما زلت أستخدمها في عملي. وللشهادة رابط يستطيع أي أحد التحقق منه، وقد تحقق منه مديري فعلاً.")
    ];

    public static readonly IReadOnlyList<DemoCoupon> Coupons =
    [
        new("WELCOME20", 20, ValidForDays: 180, MaxUses: 200),
        new("MADARIK30", 30, ValidForDays: 90, MaxUses: 50),
        new("STUDENT50", 50, ValidForDays: 30, MaxUses: 20)
    ];
}
