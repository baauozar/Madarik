namespace Madarik.Infrastructure.Seeding.Data;

internal sealed record DemoBlogComment(string LearnerEmail, string Message, bool InEnglish = false);

internal sealed record DemoBlogPost(
    string Slug,
    string CategorySlug,
    string AuthorKey,
    string CoverImageUrl,
    int DaysAgo,
    string TitleEn,
    string TitleAr,
    string ExcerptEn,
    string ExcerptAr,
    string ContentHtmlEn,
    string ContentHtmlAr)
{
    public IReadOnlyList<DemoBlogComment> Comments { get; init; } = [];
}

/// <summary>Journal articles for the demo, written by the demo instructors. Trusted HTML (the admin editor sanitises its own input).</summary>
internal static class DemoBlogPosts
{
    public static readonly IReadOnlyList<DemoBlogPost> All =
    [
        new(
            Slug: "learn-programming-from-youtube-without-getting-lost",
            CategorySlug: "programming-fundamentals",
            AuthorKey: DemoPeople.Reem,
            CoverImageUrl: "/img/blog/journal-cover-1.svg",
            DaysAgo: 3,
            TitleEn: "How to Learn Programming from YouTube Without Getting Lost",
            TitleAr: "كيف تتعلم البرمجة من يوتيوب دون أن تتوه",
            ExcerptEn: "Free videos are not the problem. Watching without a plan is. Five habits that turn a playlist into real progress.",
            ExcerptAr: "المشكلة ليست في الفيديوهات المجانية، بل في المشاهدة بلا خطة. خمس عادات تحوّل قائمة التشغيل إلى تقدّم حقيقي.",
            ContentHtmlEn: """
                <p>Some of the best programming teachers in Arabic publish everything for free on YouTube. That is a gift, and it is also a trap. It is easy to spend a month watching videos, feel busy every evening, and then open an empty editor and not know where to start.</p>
                <p>The videos are rarely the problem. The way we watch them usually is. Here are five habits that make the difference.</p>
                <h2>1. Pick one playlist and finish it</h2>
                <p>Jumping between channels feels productive because every introduction is easy to follow. But introductions are the cheapest part of any course. Choose one playlist that matches your level, and do not switch until you reach the end or have a concrete reason to leave.</p>
                <h2>2. Type every example yourself</h2>
                <p>Watching someone write code teaches you to recognise it, not to write it. Pause the video, type the example, run it, and then change one thing to see what breaks. The mistakes you make while typing are exactly the ones you would make later at work.</p>
                <h2>3. Take notes at the moment, not at the end</h2>
                <p>When something clicks, write it down with the time in the video: "08:40, why the script tag goes at the end of the body". A week later, that note is worth more than watching the whole lesson again. This is why Madarik lets you pin a note to the exact second of a lesson.</p>
                <h2>4. Test yourself before moving on</h2>
                <p>At the end of each section, close the video and try to explain what you learned in three sentences, or answer a few questions about it. If you cannot, go back. Moving on with gaps is how people end up "knowing" JavaScript but unable to write a loop.</p>
                <h2>5. Build something small every week</h2>
                <p>A personal page after HTML, a styled version of it after CSS, a tiny calculator after your first JavaScript lessons. Small projects force you to combine ideas, and they give you something to show.</p>
                <h2>Where structure helps</h2>
                <p>This is why the courses on Madarik are built from video lessons that are already published and free to watch. The videos stay with their authors, and every course page credits the channel they come from. What we add is the structure around them: sections in a sensible order, short quizzes, final projects and a place to ask questions.</p>
                <p>Whatever you choose, the rule is the same: watch less, type more.</p>
                """,
            ContentHtmlAr: """
                <p>ينشر بعض أفضل من يعلّمون البرمجة بالعربية كل ما عندهم مجاناً على يوتيوب. هذه نعمة حقيقية، لكنها أيضاً فخ. من السهل أن تقضي شهراً كاملاً في مشاهدة الفيديوهات وتشعر كل مساء أنك أنجزت شيئاً، ثم تفتح المحرر فارغاً ولا تعرف من أين تبدأ.</p>
                <p>نادراً ما تكون المشكلة في الفيديوهات نفسها، بل في طريقة مشاهدتنا لها. إليك خمس عادات تصنع الفرق.</p>
                <h2>1. اختر قائمة تشغيل واحدة وأكملها</h2>
                <p>التنقل بين القنوات يوهمك بالإنجاز، لأن كل مقدمة سهلة الفهم. لكن المقدمات أسهل ما في أي دورة. اختر قائمة واحدة تناسب مستواك، ولا تغيّرها حتى تصل إلى نهايتها أو يظهر سبب واضح لتركها.</p>
                <h2>2. اكتب كل مثال بيدك</h2>
                <p>مشاهدة شخص يكتب الشيفرة تعلّمك أن تتعرف عليها، لا أن تكتبها. أوقف الفيديو، واكتب المثال، وشغّله، ثم غيّر فيه شيئاً واحداً وانظر ما الذي ينكسر. الأخطاء التي تقع فيها وأنت تكتب هي نفسها التي ستقع فيها لاحقاً في العمل.</p>
                <h2>3. دوّن ملاحظاتك في لحظتها لا في آخر الدرس</h2>
                <p>حين تفهم فكرة ما، اكتبها مع وقتها في الفيديو: «08:40، لماذا نضع وسم <code>script</code> في آخر <code>body</code>». بعد أسبوع ستكون هذه الملاحظة أنفع من إعادة الدرس كله، ولهذا تتيح لك مَدارِك أن تثبّت ملاحظتك على الثانية نفسها من الدرس.</p>
                <h2>4. اختبر نفسك قبل أن تنتقل</h2>
                <p>في آخر كل قسم، أغلق الفيديو وحاول أن تشرح ما تعلمته في ثلاث جمل، أو أجب عن بضعة أسئلة عنه. إن لم تستطع فارجع. الانتقال مع وجود فجوات هو ما يجعل كثيرين «يعرفون» جافاسكريبت ولا يستطيعون كتابة حلقة تكرار.</p>
                <h2>5. ابنِ شيئاً صغيراً كل أسبوع</h2>
                <p>صفحة شخصية بعد HTML، ونسخة منسّقة منها بعد CSS، وآلة حاسبة صغيرة بعد أول دروس جافاسكريبت. المشاريع الصغيرة تجبرك على جمع الأفكار معاً، وتعطيك شيئاً تعرضه على غيرك.</p>
                <h2>أين يفيد التنظيم</h2>
                <p>لهذا بُنيت دورات مَدارِك من دروس فيديو منشورة ومتاحة للمشاهدة مجاناً. تبقى الفيديوهات لأصحابها، وتذكر صفحة كل دورة القناة التي جاءت منها. أما ما نضيفه فهو التنظيم من حولها: أقسام بترتيب منطقي، واختبارات قصيرة، ومشاريع نهائية، ومكان لطرح الأسئلة.</p>
                <p>ومهما كان اختيارك، فالقاعدة واحدة: شاهد أقل، واكتب أكثر.</p>
                """)
        {
            Comments =
            [
                new("mariam.saleh@madarik.test", "نصيحة كتابة الوقت مع الملاحظة غيّرت طريقتي في المذاكرة. كنت أعيد الفيديو كاملاً لأجد جملة واحدة."),
                new("anas.benali@madarik.test", "النقطة الأولى تخصني تماماً، بدأت ثلاث قوائم تشغيل ولم أكمل أياً منها. سأختار واحدة من اليوم.")
            ]
        },

        new(
            Slug: "your-first-year-in-web-development",
            CategorySlug: "web-fundamentals",
            AuthorKey: DemoPeople.Sami,
            CoverImageUrl: "/img/courses/html.svg",
            DaysAgo: 9,
            TitleEn: "Your First Year in Web Development: A Realistic Plan",
            TitleAr: "سنتك الأولى في تطوير الويب: خطة واقعية",
            ExcerptEn: "Forget the roadmaps with twenty technologies. What a sensible first year looks like, quarter by quarter, and what you can safely ignore.",
            ExcerptAr: "انسَ الخرائط التي تضم عشرين تقنية. هكذا تبدو سنة أولى معقولة، ربعاً بعد ربع، وهذا ما يمكنك تجاهله مطمئناً.",
            ContentHtmlEn: """
                <p>Search for "web developer roadmap" and you will find diagrams with twenty technologies, each with its own arrows and branches. They are accurate in the way a city map is accurate: everything is there, and none of it tells you where to walk first.</p>
                <p>Here is a plan for a first year that a working adult or a student can actually follow, at around eight to ten hours a week.</p>
                <h2>Months 1 to 3: the page itself</h2>
                <p>Learn HTML until you can write a page from memory, then CSS until you can make it look the way you planned. Spend real time on the box model and Flexbox; most layout problems you will meet for years come back to those two. Build three static pages: a profile, a restaurant menu and a copy of a page you like.</p>
                <h2>Months 4 to 6: JavaScript, slowly</h2>
                <p>Variables, conditions, loops, functions, arrays and objects, then the DOM: selecting elements, reacting to clicks, changing content. Do not rush to a framework. A to-do list and a quiz game in plain JavaScript will teach you more than a month of React tutorials built on ideas you have not met yet.</p>
                <h2>Months 7 to 9: tools and one framework</h2>
                <p>Learn Git properly, because every team uses it. Then pick one front-end framework. React is the most common choice in job listings, but the specific framework matters less than learning to think in components. Rebuild one of your earlier projects with it and notice what became easier.</p>
                <h2>Months 10 to 12: the other side</h2>
                <p>Get a first taste of the server: a small API in Node.js or ASP.NET Core, and enough SQL to create tables and query them. You do not need to become a back-end developer, but understanding where data comes from will make you a much better front-end one.</p>
                <h2>What you can ignore for now</h2>
                <ul>
                <li>Choosing the "best" framework. Pick a popular one and move on.</li>
                <li>Advanced build tooling. Use the defaults until they hurt.</li>
                <li>Every new library you see on social media. Most of them will be forgotten within a year.</li>
                </ul>
                <h2>What not to skip</h2>
                <p>Reading error messages, using the browser developer tools, and finishing small projects from start to end. None of these is a chapter in a syllabus, but they are what separates people who finish their first year from people who start it over.</p>
                """,
            ContentHtmlAr: """
                <p>ابحث عن «خارطة طريق مطوّر الويب» وستجد رسوماً فيها عشرون تقنية، لكل منها أسهم وفروع. هذه الرسوم دقيقة كما تكون خريطة المدينة دقيقة: كل شيء موجود فيها، ولا شيء منها يخبرك من أين تبدأ المشي.</p>
                <p>هذه خطة لسنة أولى يستطيع موظف أو طالب أن يتبعها فعلاً، بمعدل ثماني إلى عشر ساعات في الأسبوع.</p>
                <h2>الأشهر من 1 إلى 3: الصفحة نفسها</h2>
                <p>تعلّم HTML حتى تكتب صفحة من ذاكرتك، ثم CSS حتى تجعلها تبدو كما خططت لها. امنح نموذج الصندوق و&nbsp;Flexbox وقتاً حقيقياً، فأغلب مشكلات التخطيط التي ستقابلها لسنوات ترجع إليهما. ابنِ ثلاث صفحات ثابتة: صفحة تعريفية، وقائمة طعام لمطعم، ونسخة من صفحة تعجبك.</p>
                <h2>الأشهر من 4 إلى 6: جافاسكريبت على مهل</h2>
                <p>المتغيرات والشروط والحلقات والدوال والمصفوفات والكائنات، ثم الـ DOM: اختيار العناصر، والاستجابة للنقرات، وتغيير المحتوى. لا تستعجل الانتقال إلى إطار عمل. قائمة مهام ولعبة أسئلة بجافاسكريبت الخالصة ستعلّمانك أكثر من شهر كامل من دروس React تقوم على أفكار لم تتعرف عليها بعد.</p>
                <h2>الأشهر من 7 إلى 9: الأدوات وإطار واحد</h2>
                <p>تعلّم Git جيداً، فكل فريق يستخدمه. ثم اختر إطار عمل واحداً للواجهات. React هو الأكثر ظهوراً في إعلانات الوظائف، لكن اسم الإطار أقل أهمية من أن تتعلم التفكير بالمكوّنات. أعد بناء أحد مشاريعك السابقة به ولاحظ ما الذي صار أسهل.</p>
                <h2>الأشهر من 10 إلى 12: الجهة الأخرى</h2>
                <p>تذوّق عالم الخادم: واجهة API صغيرة بـ Node.js أو ASP.NET Core، وما يكفي من SQL لإنشاء الجداول والاستعلام منها. لست مضطراً لأن تصبح مطوّر خوادم، لكن فهمك لمصدر البيانات سيجعلك مطوّر واجهات أفضل بكثير.</p>
                <h2>ما يمكنك تجاهله الآن</h2>
                <ul>
                <li>البحث عن «أفضل» إطار عمل. اختر إطاراً شائعاً وامضِ.</li>
                <li>أدوات البناء المتقدمة. استخدم الإعدادات الافتراضية حتى تؤلمك.</li>
                <li>كل مكتبة جديدة تراها على وسائل التواصل. أغلبها سيُنسى خلال سنة.</li>
                </ul>
                <h2>ما لا ينبغي أن تتخطاه</h2>
                <p>قراءة رسائل الخطأ، واستخدام أدوات المطوّر في المتصفح، وإتمام مشاريع صغيرة من أولها إلى آخرها. هذه ليست فصولاً في منهج دراسي، لكنها ما يفصل بين من يُنهي سنته الأولى ومن يعيدها من البداية.</p>
                """),

        new(
            Slug: "five-git-commands-you-will-use-every-day",
            CategorySlug: "developer-tools",
            AuthorKey: DemoPeople.Hala,
            CoverImageUrl: "/img/courses/git.svg",
            DaysAgo: 17,
            TitleEn: "Five Git Commands You Will Use Every Day",
            TitleAr: "Git قبل وظيفتك الأولى: خمسة أوامر ستستخدمها كل يوم",
            ExcerptEn: "You do not need to master Git to start working. You need five commands, used well, and one file that keeps your secrets out of the repository.",
            ExcerptAr: "لا تحتاج إلى إتقان Git كله لتبدأ العمل. تحتاج إلى خمسة أوامر تستخدمها جيداً، وملف واحد يُبعد أسرارك عن المستودع.",
            ContentHtmlEn: """
                <p>Git has well over a hundred commands. In a normal working week, most developers use five of them. Learn these five properly and you will be comfortable on your first day in a team; the rest you can look up when you need them.</p>
                <h2>git status</h2>
                <p>Run it before everything else and after everything else. It tells you which branch you are on, which files changed, and which changes are staged for the next commit. Most Git accidents happen to people who did not look first.</p>
                <h2>git add</h2>
                <p>Staging is where you decide what belongs in the next commit. Add files one by one, or use <code>git add -p</code> to review each change before you stage it. A commit that mixes a bug fix with an unrelated rename is harder to review and harder to undo.</p>
                <h2>git commit</h2>
                <p>A commit is a saved point you can return to, with a message that explains it. Write messages for the person who will read them in six months, probably you: "Fix the total when the cart has a promo code" says much more than "update".</p>
                <h2>git log</h2>
                <p>The history is the project's memory. <code>git log --oneline</code> gives you a compact list; add a file name after it to see only the commits that touched that file. When something breaks, the log is usually the fastest way to find out what changed.</p>
                <h2>git push and git pull</h2>
                <p>Strictly speaking, two commands, but they travel together. Pull before you start working so you build on the latest version, and push when your work is ready to share. If a push is rejected, pull, resolve any conflicts, run the project again, and only then push.</p>
                <h2>And one file: .gitignore</h2>
                <p>Build output, editor settings and, above all, files with passwords or API keys should never enter a repository. Add them to <code>.gitignore</code> on the first day of a project. Removing a secret after it was pushed is far harder than never committing it, because it stays in the history.</p>
                <h2>What can wait</h2>
                <p>Rebasing, cherry-picking and the other advanced commands are useful, and you will learn them when a real situation calls for them. Until then, a clean status, small commits and clear messages will already put you ahead of many developers with more experience.</p>
                """,
            ContentHtmlAr: """
                <p>في Git أكثر من مئة أمر، وفي أسبوع عمل عادي يستخدم أغلب المطوّرين خمسة منها فقط. تعلّم هذه الخمسة جيداً وستكون مرتاحاً في يومك الأول مع أي فريق، أما البقية فابحث عنها حين تحتاجها.</p>
                <h2>git status</h2>
                <p>شغّله قبل كل شيء وبعد كل شيء. يخبرك على أي فرع أنت، وأي الملفات تغيّرت، وأي التغييرات جاهزة للـ commit التالي. أغلب حوادث Git تقع لمن لم ينظر أولاً.</p>
                <h2>git add</h2>
                <p>في مرحلة التجهيز تقرر ما الذي ينتمي إلى الـ commit التالي. أضف الملفات واحداً واحداً، أو استخدم <code>git add -p</code> لتراجع كل تغيير قبل تجهيزه. الـ commit الذي يخلط إصلاح خطأ بإعادة تسمية لا علاقة لها به أصعب في المراجعة وأصعب في التراجع عنه.</p>
                <h2>git commit</h2>
                <p>الـ commit نقطة محفوظة يمكنك الرجوع إليها، مع رسالة تشرحها. اكتب رسائلك لمن سيقرؤها بعد ستة أشهر، وغالباً سيكون أنت: «إصلاح المجموع حين تحتوي السلة على كود خصم» تقول أكثر بكثير من «تحديث».</p>
                <h2>git log</h2>
                <p>تاريخ المستودع هو ذاكرة المشروع. يعطيك <code>git log --oneline</code> قائمة مختصرة، وإذا أضفت اسم ملف بعده رأيت فقط الـ commits التي غيّرته. وحين يتعطل شيء، يكون السجل غالباً أسرع طريق لمعرفة ما الذي تغيّر.</p>
                <h2>git push و&nbsp;git pull</h2>
                <p>هما أمران في الحقيقة، لكنهما يسيران معاً. اسحب التحديثات قبل أن تبدأ العمل لتبني على آخر نسخة، وادفع عملك حين يصبح جاهزاً للمشاركة. وإن رُفض الدفع، فاسحب أولاً، وحلّ أي تعارض، وشغّل المشروع من جديد، ثم ادفع بعد ذلك فقط.</p>
                <h2>وملف واحد: .gitignore</h2>
                <p>ملفات البناء وإعدادات المحرر، وقبل كل شيء الملفات التي فيها كلمات مرور أو مفاتيح API، لا مكان لها في المستودع. أضفها إلى <code>.gitignore</code> في اليوم الأول من المشروع، فإزالة سرّ بعد رفعه أصعب بكثير من عدم إضافته أصلاً، لأنه يبقى في تاريخ المستودع.</p>
                <h2>ما يمكنه أن ينتظر</h2>
                <p>أوامر مثل rebase و&nbsp;cherry-pick وغيرها مفيدة، وستتعلمها حين يفرضها عليك موقف حقيقي. وحتى ذلك الحين، فإن حالة نظيفة، و&nbsp;commits صغيرة، ورسائل واضحة ستضعك أمام كثير من المطوّرين الأكثر خبرة منك.</p>
                """)
        {
            Comments =
            [
                new("ahmed.nabil@madarik.test", "لم أكن أعرف git add -p من قبل، اكتشاف حقيقي بالنسبة لي. شكراً على المقال.")
            ]
        },

        new(
            Slug: "reading-error-messages-is-a-skill",
            CategorySlug: "frontend-development",
            AuthorKey: DemoPeople.Reem,
            CoverImageUrl: "/img/courses/javascript.svg",
            DaysAgo: 26,
            TitleEn: "Reading Error Messages Is a Skill You Can Learn",
            TitleAr: "قراءة رسائل الخطأ مهارة يمكن تعلّمها",
            ExcerptEn: "Beginners see a red wall of text and panic. Experienced developers see a map. How to read an error from the top, and what to search for.",
            ExcerptAr: "يرى المبتدئ جداراً أحمر من النصوص فيرتبك، ويرى المطوّر المتمرس خريطة. كيف تقرأ رسالة الخطأ من أولها، وعمّ تبحث.",
            ContentHtmlEn: """
                <p>Ask an experienced developer what changed the most in their first year, and many will say the same thing: they stopped being afraid of error messages. The messages did not get shorter. They learned to read them.</p>
                <h2>Read the first line, slowly</h2>
                <p>Most errors state the problem in their first line, in plain words: <code>TypeError: Cannot read properties of undefined (reading 'name')</code>. That sentence already tells you a lot. Something you expected to be an object was <code>undefined</code>, and the code tried to read <code>name</code> from it. Before you search anything, say the sentence back to yourself in your own words.</p>
                <h2>Find the line that is yours</h2>
                <p>Below the message comes the stack trace: the chain of function calls that led to the error. It often starts inside a library or the framework, which is rarely where the mistake is. Scan down until you reach the first file you wrote. That line, and the few lines before it, are where to look.</p>
                <h2>Ask what you expected</h2>
                <p>An error is the gap between what you expected and what happened. Put a <code>console.log</code> or a breakpoint just before the failing line and check the actual values. In most cases one of them is not what you assumed: an empty array, a string where you expected a number, a response that has not arrived yet.</p>
                <h2>Search the right words</h2>
                <p>When you do search, copy the error type and the fixed part of the message, and leave out your own variable and file names. "Cannot read properties of undefined reading" will find thousands of useful answers; your exact line with your variable names will find none.</p>
                <h2>Change one thing at a time</h2>
                <p>Tempting as it is to try five fixes at once, you will not know which one worked, or which one caused the next error. Change one thing, run again, and read the new message. A different error is often good news: it means you moved forward.</p>
                <h2>Keep a small error diary</h2>
                <p>Write down the errors that cost you more than twenty minutes, with the cause and the fix in a line or two. After a few months you will notice that the same five or six mistakes cause most of your trouble, and you will start to recognise them the moment they appear.</p>
                """,
            ContentHtmlAr: """
                <p>اسأل مطوّراً متمرساً عمّا تغيّر فيه أكثر من غيره في سنته الأولى، وسيقول لك كثيرون الشيء نفسه: توقفت عن الخوف من رسائل الخطأ. الرسائل لم تقصر، لكنهم تعلّموا قراءتها.</p>
                <h2>اقرأ السطر الأول على مهل</h2>
                <p>أغلب الأخطاء تذكر المشكلة في سطرها الأول بكلمات واضحة: <code dir="ltr">TypeError: Cannot read properties of undefined (reading 'name')</code>. هذه الجملة وحدها تخبرك بالكثير: شيء كنت تتوقعه كائناً كان <code>undefined</code>، وحاولت الشيفرة أن تقرأ منه <code>name</code>. وقبل أن تبحث عن أي شيء، أعد صياغة الجملة لنفسك بكلماتك.</p>
                <h2>ابحث عن السطر الذي كتبته أنت</h2>
                <p>تحت الرسالة يأتي ما يسمى stack trace، أي سلسلة استدعاءات الدوال التي أوصلت إلى الخطأ. وكثيراً ما تبدأ داخل مكتبة أو إطار عمل، ونادراً ما يكون الخطأ هناك. انزل في القائمة حتى تصل إلى أول ملف كتبته بنفسك. ذلك السطر، والأسطر القليلة التي قبله، هي مكان البحث.</p>
                <h2>اسأل نفسك: ماذا كنت أتوقع؟</h2>
                <p>الخطأ هو الفجوة بين ما توقعته وما حدث فعلاً. ضع <code>console.log</code> أو نقطة توقف قبل السطر الذي فشل مباشرة، وافحص القيم الحقيقية. في أغلب الحالات ستجد إحداها مختلفة عمّا افترضت: مصفوفة فارغة، أو نص في مكان رقم، أو استجابة لم تصل بعد.</p>
                <h2>ابحث بالكلمات الصحيحة</h2>
                <p>حين تبحث، انسخ نوع الخطأ والجزء الثابت من الرسالة، واترك أسماء متغيراتك وملفاتك جانباً. عبارة مثل «Cannot read properties of undefined reading» ستجد لها آلاف الإجابات المفيدة، أما سطرك بأسماء متغيراتك فلن تجد له شيئاً.</p>
                <h2>غيّر شيئاً واحداً في كل مرة</h2>
                <p>مغرٍ أن تجرب خمسة حلول دفعة واحدة، لكنك لن تعرف أيها نجح، ولا أيها سبّب الخطأ التالي. غيّر شيئاً واحداً، وشغّل من جديد، واقرأ الرسالة الجديدة. وظهور خطأ مختلف كثيراً ما يكون خبراً جيداً، فهو يعني أنك تقدمت خطوة.</p>
                <h2>احتفظ بمفكرة صغيرة للأخطاء</h2>
                <p>دوّن الأخطاء التي أخذت منك أكثر من عشرين دقيقة، مع سببها وحلّها في سطر أو سطرين. بعد بضعة أشهر ستلاحظ أن خمسة أو ستة أخطاء متكررة تسبب أغلب متاعبك، وستبدأ تعرفها لحظة ظهورها.</p>
                """)
        {
            Comments =
            [
                new("sara.alqahtani@madarik.test", "The error diary is a great idea. I started one last week and I already see the same three mistakes again and again.", InEnglish: true)
            ]
        },

        new(
            Slug: "why-every-developer-should-learn-sql",
            CategorySlug: "databases",
            AuthorKey: DemoPeople.Omar,
            CoverImageUrl: "/img/courses/sql-server.svg",
            DaysAgo: 38,
            TitleEn: "Why Every Developer Should Learn SQL, Even with an ORM",
            TitleAr: "لماذا يحتاج كل مطوّر إلى SQL حتى مع وجود ORM",
            ExcerptEn: "Entity Framework, Prisma and friends write SQL for you. Here is why you should still be able to read it, and the four ideas worth learning first.",
            ExcerptAr: "أدوات مثل Entity Framework و Prisma تكتب SQL بدلاً منك. لهذا ما زلت تحتاج إلى قراءتها، وهذه أربع أفكار تستحق أن تبدأ بها.",
            ContentHtmlEn: """
                <p>Modern frameworks make databases feel almost invisible. You write a query in C# or JavaScript, and an ORM such as Entity Framework or Prisma turns it into SQL and sends it to the server. For a new developer it is tempting to conclude that SQL is something you no longer need.</p>
                <p>In my experience it is the opposite. The ORM saves you typing; it does not save you from understanding.</p>
                <h2>The slow page is usually a query</h2>
                <p>When a page that was fast in development takes four seconds in production, the cause is very often the database: a query that loads a whole table, a missing index, or a loop that sends one query per row. You can only see that if you can read the SQL your ORM generated and recognise what is wrong with it.</p>
                <h2>Four ideas worth learning first</h2>
                <ul>
                <li><strong>Tables, keys and relationships.</strong> What a primary key is, what a foreign key protects, and why a many-to-many relationship needs a table of its own.</li>
                <li><strong>Normalization.</strong> Not to recite the normal forms, but to notice when the same fact is stored in two places and will one day disagree with itself.</li>
                <li><strong>Filtering, joining and grouping.</strong> WHERE, JOIN and GROUP BY cover most of the questions a business will ever ask its data.</li>
                <li><strong>Indexes.</strong> What they are, what they cost on every insert, and how to tell whether a query uses one.</li>
                </ul>
                <h2>Read what your ORM writes</h2>
                <p>Every serious ORM can log the SQL it sends. Turn that on in development and look at it from time to time, especially for pages that list many rows. You will learn more SQL this way than from any tutorial, because the examples are your own.</p>
                <h2>Know when to step outside</h2>
                <p>Reports, bulk updates and complex searches are often clearer and faster in plain SQL or in a view. Knowing SQL means you can make that choice on purpose, rather than fighting the ORM for an afternoon.</p>
                <h2>Start small</h2>
                <p>Install SQL Server Developer edition or any free database, create three related tables about something you know well, such as a small library or a football league, and answer ten questions about them with queries. That one exercise covers most of what a junior developer needs on day one.</p>
                """,
            ContentHtmlAr: """
                <p>تجعل الأطر الحديثة قاعدة البيانات شبه مخفية. تكتب استعلاماً بلغة C# أو جافاسكريبت، فتحوّله أداة ORM مثل Entity Framework أو Prisma إلى SQL وترسله إلى الخادم. ومن السهل أن يستنتج المطوّر الجديد أن SQL لم تعد شيئاً يحتاجه.</p>
                <p>وتجربتي تقول العكس تماماً: أداة الـ ORM توفّر عليك الكتابة، لكنها لا تعفيك من الفهم.</p>
                <h2>الصفحة البطيئة غالباً استعلام</h2>
                <p>حين تستغرق صفحةٌ كانت سريعة أثناء التطوير أربع ثوانٍ في بيئة الإنتاج، يكون السبب في أغلب الأحيان قاعدة البيانات: استعلام يحمّل جدولاً كاملاً، أو فهرس غير موجود، أو حلقة ترسل استعلاماً لكل صف. ولن ترى ذلك إلا إذا كنت تقرأ SQL التي ولّدتها الأداة وتعرف ما الخطأ فيها.</p>
                <h2>أربع أفكار تستحق أن تبدأ بها</h2>
                <ul>
                <li><strong>الجداول والمفاتيح والعلاقات.</strong> ما المفتاح الأساسي، وما الذي يحميه المفتاح الأجنبي، ولماذا تحتاج العلاقة من نوع «متعدد إلى متعدد» إلى جدول خاص بها.</li>
                <li><strong>التطبيع.</strong> لا لتحفظ الصيغ العادية، بل لتنتبه حين تُخزَّن المعلومة نفسها في مكانين، فتختلف النسختان يوماً ما.</li>
                <li><strong>التصفية والربط والتجميع.</strong> أوامر WHERE و&nbsp;JOIN و&nbsp;GROUP BY تغطي أغلب الأسئلة التي ستطرحها أي جهة على بياناتها.</li>
                <li><strong>الفهارس.</strong> ما هي، وكم تكلّف مع كل إضافة، وكيف تعرف إن كان استعلامك يستخدمها.</li>
                </ul>
                <h2>اقرأ ما تكتبه الأداة</h2>
                <p>كل أداة ORM جادة تستطيع تسجيل SQL التي ترسلها. فعّل ذلك أثناء التطوير وألقِ نظرة عليه بين حين وآخر، خصوصاً في الصفحات التي تعرض صفوفاً كثيرة. ستتعلم SQL بهذه الطريقة أكثر مما تتعلمه من أي شرح، لأن الأمثلة أمثلتك أنت.</p>
                <h2>اعرف متى تخرج عنها</h2>
                <p>التقارير، والتحديثات الجماعية، وعمليات البحث المعقدة، كثيراً ما تكون أوضح وأسرع بـ SQL مباشرة أو داخل view. ومعرفتك بـ SQL تعني أنك تختار ذلك عن وعي، بدل أن تقضي فترة ما بعد الظهر في مصارعة الأداة.</p>
                <h2>ابدأ صغيراً</h2>
                <p>ثبّت إصدار Developer من SQL Server أو أي قاعدة بيانات مجانية، وأنشئ ثلاثة جداول مترابطة عن شيء تعرفه جيداً، كمكتبة صغيرة أو دوري لكرة القدم، ثم أجب عن عشرة أسئلة عنها باستعلامات. هذا التمرين وحده يغطي أغلب ما يحتاجه المطوّر المبتدئ في يومه الأول.</p>
                """),

        new(
            Slug: "build-small-projects",
            CategorySlug: "programming-fundamentals",
            AuthorKey: DemoPeople.Yousef,
            CoverImageUrl: "/img/courses/python.svg",
            DaysAgo: 52,
            TitleEn: "Build Small Projects: The Fastest Way to Make What You Learn Stick",
            TitleAr: "ابنِ مشاريع صغيرة: أسرع طريق لتثبيت ما تتعلمه",
            ExcerptEn: "A finished calculator teaches more than an unfinished social network. Why small projects work, and ten ideas sized for a weekend.",
            ExcerptAr: "آلة حاسبة مكتملة تعلّمك أكثر من شبكة اجتماعية لم تكتمل. لماذا تنجح المشاريع الصغيرة، وعشر أفكار على مقاس عطلة نهاية الأسبوع.",
            ContentHtmlEn: """
                <p>Almost every beginner has the same ambitious first project: a social network, a full online store, a clone of a famous app. Almost every one of those projects is abandoned in its second week, and the beginner takes away the wrong lesson: "I am not good enough yet."</p>
                <p>The problem was the size, not the person. Small projects work better for three reasons.</p>
                <h2>Why small works</h2>
                <ul>
                <li><strong>You finish them.</strong> Finishing is a skill of its own: handling edge cases, cleaning up, writing a short README. You only practise it by reaching the end.</li>
                <li><strong>They combine ideas.</strong> A lesson teaches one concept at a time. A project forces you to use loops, functions and input together, which is where real understanding forms.</li>
                <li><strong>They are easy to show.</strong> Five small, working projects on a GitHub profile say more to an employer than one impressive-sounding repository that does not run.</li>
                </ul>
                <h2>Ten ideas sized for a weekend</h2>
                <ol>
                <li>A personal profile page in HTML and CSS.</li>
                <li>A tip calculator that splits a bill between friends.</li>
                <li>A to-do list that keeps its items after a page refresh.</li>
                <li>A quiz game with a score at the end.</li>
                <li>A unit converter for length, weight and temperature.</li>
                <li>A Python script that renames the photos in a folder by date.</li>
                <li>A monthly spending summary that reads a CSV file.</li>
                <li>A small Node.js server that serves three pages.</li>
                <li>A bracket checker built on a stack, like the one in our data structures course.</li>
                <li>A library database with three tables and ten useful queries.</li>
                </ol>
                <h2>Make each one a little harder</h2>
                <p>When a project works, add one thing you have not done before: save data in local storage, validate the input, support Arabic and English, write one automated test. Each addition is small, and together they cover most of what a junior role asks for.</p>
                <h2>Write down what you learned</h2>
                <p>Close every project with three lines in its README: what it does, what was hard, and what you would do differently. In a year those notes will show you how far you have come, and they will give you something specific to talk about in an interview.</p>
                """,
            ContentHtmlAr: """
                <p>لدى كل مبتدئ تقريباً المشروع الأول الطموح نفسه: شبكة اجتماعية، أو متجر إلكتروني كامل، أو نسخة من تطبيق مشهور. وكل هذه المشاريع تقريباً تُترك في أسبوعها الثاني، ويخرج منها المبتدئ بالدرس الخطأ: «لست جيداً بما يكفي بعد».</p>
                <p>المشكلة كانت في حجم المشروع لا في الشخص. والمشاريع الصغيرة تنجح أكثر لثلاثة أسباب.</p>
                <h2>لماذا ينجح الصغير</h2>
                <ul>
                <li><strong>لأنك تنهيها.</strong> الإنهاء مهارة قائمة بذاتها: التعامل مع الحالات الطرفية، والتنظيف، وكتابة ملف README قصير. ولا تتدرب عليها إلا إذا وصلت إلى النهاية.</li>
                <li><strong>لأنها تجمع الأفكار.</strong> الدرس يعلّمك فكرة واحدة في كل مرة، أما المشروع فيجبرك على استخدام الحلقات والدوال والمدخلات معاً، وهناك يتكوّن الفهم الحقيقي.</li>
                <li><strong>لأنها سهلة العرض.</strong> خمسة مشاريع صغيرة تعمل في حسابك على GitHub تقول لصاحب العمل أكثر مما يقوله مستودع واحد باسم لامع لا يعمل.</li>
                </ul>
                <h2>عشر أفكار على مقاس عطلة نهاية الأسبوع</h2>
                <ol>
                <li>صفحة تعريفية شخصية بـ HTML و&nbsp;CSS.</li>
                <li>حاسبة للإكرامية تقسم الفاتورة بين الأصدقاء.</li>
                <li>قائمة مهام تحتفظ بعناصرها بعد تحديث الصفحة.</li>
                <li>لعبة أسئلة تعرض النتيجة في النهاية.</li>
                <li>محوّل وحدات للطول والوزن ودرجة الحرارة.</li>
                <li>سكربت بايثون يعيد تسمية الصور في مجلد حسب تاريخها.</li>
                <li>ملخص للمصاريف الشهرية يقرأ ملف CSV.</li>
                <li>خادم صغير بـ Node.js يقدّم ثلاث صفحات.</li>
                <li>أداة تفحص توازن الأقواس باستخدام المكدّس، كالتي في دورتنا عن هياكل البيانات.</li>
                <li>قاعدة بيانات لمكتبة فيها ثلاثة جداول وعشرة استعلامات مفيدة.</li>
                </ol>
                <h2>صعّب كل مشروع قليلاً</h2>
                <p>حين يعمل المشروع، أضف إليه شيئاً لم تفعله من قبل: احفظ البيانات في التخزين المحلي، أو تحقّق من صحة المدخلات، أو اجعله يدعم العربية والإنجليزية، أو اكتب له اختباراً آلياً واحداً. كل إضافة صغيرة، لكنها مجتمعة تغطي أغلب ما تطلبه الوظيفة الأولى.</p>
                <h2>دوّن ما تعلمته</h2>
                <p>اختم كل مشروع بثلاثة أسطر في ملف README: ماذا يفعل، وما الذي كان صعباً، وما الذي كنت ستفعله بطريقة أخرى. بعد سنة ستريك هذه الملاحظات كم تقدمت، وستعطيك شيئاً محدداً تتحدث عنه في المقابلة.</p>
                """)
    ];
}
