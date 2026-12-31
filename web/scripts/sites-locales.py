# Source of web/src/locales/{en,vi}.sites.json: one table, both languages, so the two files always have the same keys.
# Run after changing a string: python web/scripts/sites-locales.py  (the lint step checks both files have the same keys).
import json, os

L = {
  "menu": {"sites": ("Sites", "Site")},
  "header": {"language": ("Language", "Ngôn ngữ"), "apps": ("Your organization's apps", "Ứng dụng của tổ chức")},
  "common": {"save": ("Save", "Lưu"), "cancel": ("Cancel", "Hủy"), "delete": ("Delete", "Xóa"), "yes": ("Yes", "Có"), "no": ("No", "Không"),
             "confirm": ("Confirm", "Xác nhận"), "edit": ("Edit", "Sửa"), "close": ("Close", "Đóng")},
  "sites": {
    "type": ("Type", "Loại"),
    "hub": ("Hub", "Hub"),
    "follow": ("Follow", "Theo dõi"), "unfollow": ("Stop following", "Bỏ theo dõi"),
    "followed": ("You follow this site", "Đã theo dõi site"), "unfollowed": ("You no longer follow this site", "Đã bỏ theo dõi site"),
    "following": ("Following", "Đang theo dõi"),
    "readOnlyBanner": ("This site is read only (maintenance). You can read it but not change it.", "Site đang ở chế độ chỉ đọc (bảo trì): xem được, không sửa được."),
    "archivedBanner": ("This site is archived: read only.", "Site đã lưu trữ: chỉ đọc."),
    "types": {
      "team": ("Team site", "Site nhóm"), "teamHint": ("Work together: share documents, plan, track.", "Làm việc chung: chia sẻ tài liệu, lập kế hoạch, theo dõi công việc."),
      "communication": ("Communication site", "Site truyền thông"),
      "communicationHint": ("Inform many people: news, events, resources, few authors.", "Truyền đạt tới nhiều người: tin tức, sự kiện, tài nguyên; ít người soạn."),
    },
    "privacy": {"private": ("Private — members only", "Riêng tư — chỉ thành viên"), "public": ("Public — everyone in the organisation", "Công khai — mọi người trong tổ chức")},
    "languages": {"en": ("English", "Tiếng Anh"), "vi": ("Vietnamese", "Tiếng Việt"), "fr": ("French", "Tiếng Pháp"), "de": ("German", "Tiếng Đức"),
                  "es": ("Spanish", "Tiếng Tây Ban Nha"), "it": ("Italian", "Tiếng Ý"), "pt": ("Portuguese", "Tiếng Bồ Đào Nha"), "ja": ("Japanese", "Tiếng Nhật"),
                  "ko": ("Korean", "Tiếng Hàn"), "zh": ("Chinese", "Tiếng Trung"), "th": ("Thai", "Tiếng Thái"), "id": ("Indonesian", "Tiếng Indonesia"),
                  "ms": ("Malay", "Tiếng Mã Lai"), "ar": ("Arabic", "Tiếng Ả Rập"), "he": ("Hebrew", "Tiếng Do Thái"), "ru": ("Russian", "Tiếng Nga")},
    "start": {
      "title": ("Sites", "Site"), "description": ("Sites you visit, follow and can open.", "Site bạn hay vào, theo dõi và mở được."),
      "frequent": ("Frequent", "Hay vào"), "followed": ("Following", "Đang theo dõi"), "suggested": ("Suggested", "Gợi ý"), "all": ("All sites", "Mọi site"),
      "search": ("Find a site", "Tìm site"),
      "empty": {"frequent": ("Sites you visit will show here.", "Site bạn vào sẽ hiện ở đây."), "followed": ("Follow a site to find it here.", "Theo dõi một site để thấy ở đây."),
                "suggested": ("No suggestion for now: you already know every site you can open.", "Chưa có gợi ý: bạn đã biết mọi site mình mở được."),
                "all": ("No site yet.", "Chưa có site nào.")},
    },
    "create": {
      "button": ("Create site", "Tạo site"), "title": ("Create a site", "Tạo site"),
      "stepType": ("Type", "Loại site"), "stepTemplate": ("Template", "Mẫu"), "stepDetails": ("Details", "Thông tin"),
      "next": ("Next", "Tiếp"), "back": ("Back", "Quay lại"), "create": ("Create site", "Tạo site"), "sendRequest": ("Send request", "Gửi yêu cầu"),
      "name": ("Site name", "Tên site"), "nameRequired": ("Enter a site name.", "Vui lòng nhập tên site."),
      "address": ("Site address", "Địa chỉ site"), "addressRequired": ("Enter a site address.", "Vui lòng nhập địa chỉ site."),
      "addressHint": ("Lower-case letters, digits and _ - ' . — checked as you type.", "Chữ thường không dấu, chữ số và _ - ' . — kiểm tra ngay khi gõ."),
      "description": ("Description", "Mô tả"), "privacy": ("Privacy", "Quyền riêng tư"), "language": ("Default language", "Ngôn ngữ mặc định"),
      "timeZone": ("Time zone", "Múi giờ"),
      "classification": ("Classification label", "Nhãn phân loại"),
      "classificationHint": ("New files in the site get this label.", "Tệp mới trong site được gắn nhãn này."), "reason": ("Why do you need this site?", "Lý do cần site"),
      "approvalNeeded": ("Your organisation approves new sites: an administrator will review your request.", "Tổ chức duyệt site mới: quản trị viên sẽ xem xét yêu cầu của bạn."),
      "requestSent": ("Request sent", "Đã gửi yêu cầu"), "requestSentHint": ("You will be notified when an administrator decides.", "Bạn sẽ nhận thông báo khi quản trị viên quyết định."),
    },
    "templates": {
      "blank-team": {"name": ("Blank team site", "Site nhóm trống"), "description": ("Only the default libraries.", "Chỉ có các thư viện mặc định.")},
      "blank-communication": {"name": ("Blank communication site", "Site truyền thông trống"), "description": ("Only the default libraries.", "Chỉ có các thư viện mặc định.")},
      "team-project": {"name": ("Project", "Dự án"), "description": ("Plans, design, meeting notes and progress of a project.", "Kế hoạch, thiết kế, biên bản họp và tiến độ của dự án.")},
      "team-department": {"name": ("Department team", "Phòng ban"), "description": ("Documents, reports and forms a department works on.", "Văn bản, báo cáo và biểu mẫu của phòng ban.")},
      "team-training": {"name": ("Training design", "Thiết kế đào tạo"), "description": ("Courses, materials and recordings a training team prepares.", "Khoá học, tài liệu và bản ghi nhóm đào tạo chuẩn bị.")},
      "team-standard": {"name": ("Standard team", "Nhóm làm việc"), "description": ("News, documents, links and activity of a team.", "Tin tức, tài liệu, liên kết và hoạt động của nhóm.")},
      "team-course": {"name": ("Training course", "Khoá học"), "description": ("One course: schedule, materials and announcements for its learners.", "Một khoá học: lịch học, tài liệu và thông báo cho người học.")},
      "team-crisis": {"name": ("Crisis response team", "Nhóm ứng phó sự cố"), "description": ("Plan, tasks and messages of the team that handles an incident.", "Kế hoạch, công việc và thông tin của nhóm xử lý sự cố.")},
      "team-onboarding": {"name": ("Onboarding team", "Đón người mới của nhóm"), "description": ("How a team welcomes someone new: checklist, training and people.", "Cách nhóm đón người mới: việc cần làm, đào tạo và con người.")},
      "team-event": {"name": ("Event planning", "Chuẩn bị sự kiện"), "description": ("Tasks, budget files and messages of a team preparing an event.", "Công việc, ngân sách và truyền thông của nhóm tổ chức sự kiện.")},
      "team-helpdesk": {"name": ("IT help desk", "Hỗ trợ công nghệ thông tin"), "description": ("Tickets, devices and answers for the people IT supports.", "Yêu cầu hỗ trợ, thiết bị và giải đáp cho người dùng.")},
      "team-retail": {"name": ("Retail management", "Quản lý chuỗi cửa hàng"), "description": ("News, targets and guidance for the people who run stores.", "Tin tức, chỉ tiêu và hướng dẫn cho người điều hành cửa hàng.")},
      "team-store": {"name": ("Store team", "Nhóm cửa hàng"), "description": ("Tasks, stock and news of the people in one store.", "Công việc, hàng tồn và tin tức của một cửa hàng.")},
      "comm-topic": {"name": ("Standard communication", "Truyền thông theo chủ đề"), "description": ("News, events and documents on a topic, for many readers.", "Tin tức, sự kiện và tài liệu về một chủ đề, cho nhiều người đọc.")},
      "comm-home": {"name": ("Organisation home", "Trang chủ tổ chức"), "description": ("The front door of the organisation: news, events, links and sites.", "Cửa chính của tổ chức: tin tức, sự kiện, liên kết và các site.")},
      "comm-department": {"name": ("Department", "Giới thiệu phòng ban"), "description": ("The public face of a department: people, priorities, news and documents.", "Bộ mặt của phòng ban: con người, ưu tiên, tin tức và tài liệu.")},
      "comm-hr": {"name": ("Human resources", "Nhân sự"), "description": ("Benefits, pay, careers and policies for every employee.", "Phúc lợi, lương thưởng, phát triển nghề nghiệp và quy định cho mọi nhân viên.")},
      "comm-leadership": {"name": ("Leadership connection", "Kết nối lãnh đạo"), "description": ("Leaders share where the organisation is going and answer questions.", "Lãnh đạo chia sẻ định hướng và trả lời câu hỏi.")},
      "comm-learning": {"name": ("Learning central", "Trung tâm học tập"), "description": ("Courses, events and resources for everyone who wants to learn.", "Khoá học, sự kiện và tài nguyên cho người muốn học.")},
      "comm-onboarding": {"name": ("New employee onboarding", "Chào đón nhân viên mới"), "description": ("Guides newcomers through their first weeks.", "Dẫn dắt nhân viên mới qua những tuần đầu.")},
      "comm-brand": {"name": ("Brand central", "Trung tâm thương hiệu"), "description": ("Logos, colours, templates and the rules for using them.", "Logo, màu sắc, mẫu và quy tắc sử dụng.")},
      "comm-showcase": {"name": ("Showcase", "Trưng bày"), "description": ("Pictures and stories of a product, a team or an event.", "Hình ảnh và câu chuyện về sản phẩm, nhóm hoặc sự kiện.")},
      "comm-volunteer": {"name": ("Volunteer centre", "Trung tâm tình nguyện"), "description": ("Joining, training and upcoming activities for volunteers.", "Tham gia, hướng dẫn và hoạt động sắp tới cho tình nguyện viên.")},
      "comm-internal": {"name": ("Internal communications", "Truyền thông nội bộ"), "description": ("News and resources for everyone.", "Tin tức và tài nguyên cho cả tổ chức.")},
      "comm-event": {"name": ("Event", "Sự kiện"), "description": ("Agenda, speakers and materials of an event.", "Chương trình, diễn giả và tài liệu sự kiện.")},
      "comm-crisis": {"name": ("Crisis communications", "Truyền thông khủng hoảng"), "description": ("Official updates and guidance during an incident.", "Cập nhật và hướng dẫn chính thức khi có sự cố.")},
    },
    "nav": {
      "label": ("Site navigation", "Điều hướng site"), "title": ("Site navigation", "Điều hướng site"),
      "edit": ("Edit", "Sửa"), "editTitle": ("Edit site navigation", "Sửa điều hướng site"), "footerTitle": ("Footer links", "Liên kết chân trang"),
      "add": ("Add link", "Thêm liên kết"), "addChild": ("Add sub-link", "Thêm liên kết con"), "newLink": ("New link", "Liên kết mới"),
      "empty": ("No link yet.", "Chưa có liên kết."), "moveUp": ("Move up", "Lên"), "moveDown": ("Move down", "Xuống"),
      "limits": ("Up to {{levels}} levels and 500 links per level. Drag to reorder.", "Tối đa {{levels}} cấp, 500 liên kết mỗi cấp. Kéo thả để sắp xếp."),
      "editLink": ("Edit link", "Sửa liên kết"), "linkTitle": ("Title", "Tên liên kết"), "target": ("Opens", "Mở tới"),
      "targets": {"url": ("Address", "Địa chỉ"), "library": ("Document library", "Thư viện tài liệu"), "label": ("Label (no link)", "Nhãn (không liên kết)"),
                  "page": ("Page", "Trang"), "list": ("List", "Danh sách"), "site": ("Site", "Site")},
      "url": ("Address", "Địa chỉ"), "urlHint": ("http(s)://…, mailto:… or a path starting with /", "http(s)://…, mailto:… hoặc đường dẫn bắt đầu bằng /"),
      "library": ("Library", "Thư viện"), "newTab": ("Open in a new tab", "Mở ở thẻ mới"), "translations": ("Translated titles", "Tên đã dịch"),
      "audiences": ("Audiences", "Đối tượng mục tiêu"), "audiencesHint": ("Only these groups see the link (empty = everyone).", "Chỉ các nhóm này thấy liên kết (để trống = mọi người)."),
      "selectHint": ("Select a link to edit it.", "Chọn một liên kết để sửa."),
      "source": ("Navigation links", "Liên kết điều hướng"), "sources": {"links": ("Edited here", "Sửa tại đây"), "terms": ("From a term set", "Từ tập thuật ngữ")},
      "termSet": ("Term set", "Tập thuật ngữ"),
      "termSetHint": ("The terms are the links, up to 3 levels, in the term set's order. Set each term's link in the term store; the links edited here are kept for switching back.",
                      "Các thuật ngữ là liên kết, tối đa 3 cấp, theo thứ tự của tập. Đặt liên kết của từng thuật ngữ ở kho thuật ngữ; các liên kết sửa tại đây vẫn được giữ để chuyển lại."),
    },
    "picker": {
      "choose": ("Choose an image", "Chọn ảnh"), "title": ("Choose an image", "Chọn ảnh"), "stock": ("Stock images", "Ảnh có sẵn"), "web": ("Web search", "Tìm trên web"),
      "copying": ("Copying the image to the site…", "Đang chép ảnh vào site…"), "webSearch": ("Search for images on the web", "Tìm ảnh trên web"), "more": ("More", "Xem thêm"),
      "nothing": ("No image found.", "Không tìm thấy ảnh nào."),
      "webHint": ("Images from Wikimedia Commons that are in the public domain. English words find the most. You are responsible for how you use an image, for example when it shows people.",
                  "Ảnh thuộc phạm vi công cộng từ Wikimedia Commons. Từ khoá tiếng Anh cho nhiều kết quả nhất. Bạn tự chịu trách nhiệm về cách dùng ảnh, ví dụ ảnh có người."),
      "stockNames": {
        "mountains-morning": ("Mountains in the morning", "Núi buổi sáng"), "mountains-sunset": ("Mountains at sunset", "Núi lúc hoàng hôn"), "hills-green": ("Green hills", "Đồi xanh"),
        "dunes": ("Dunes", "Đồi cát"), "night-peaks": ("Peaks at night", "Đỉnh núi ban đêm"), "city-day": ("City by day", "Thành phố ban ngày"), "city-night": ("City by night", "Thành phố ban đêm"),
        "leaves": ("Leaves", "Lá cây"), "waves-blue": ("Blue waves", "Sóng xanh dương"), "waves-teal": ("Teal waves", "Sóng xanh ngọc"), "waves-violet": ("Violet waves", "Sóng tím"),
        "confetti": ("Confetti", "Hoa giấy"), "mesh-dawn": ("Dawn colours", "Màu bình minh"), "mesh-ocean": ("Ocean colours", "Màu đại dương"), "mesh-berry": ("Berry colours", "Màu quả mọng"),
        "mesh-mint": ("Mint colours", "Màu bạc hà"), "triangles-blue": ("Blue triangles", "Tam giác xanh"), "triangles-warm": ("Warm triangles", "Tam giác màu ấm"),
        "contours-green": ("Green contour lines", "Đường đồng mức xanh"), "contours-paper": ("Contour lines on paper", "Đường đồng mức trên giấy"),
        "dots-slate": ("Dots on slate", "Chấm trên nền đá phiến"), "dots-light": ("Dots on white", "Chấm trên nền trắng"),
        "network-blue": ("Network on blue", "Mạng lưới nền xanh"), "network-light": ("Network on white", "Mạng lưới nền trắng")},
    },
    "look": {
      "theme": ("Theme", "Chủ đề"), "header": ("Header", "Đầu trang"), "background": ("Background", "Nền"),
      "layouts": {"minimal": ("Minimal", "Tối giản"), "compact": ("Compact", "Gọn"), "standard": ("Standard", "Chuẩn"), "extended": ("Extended", "Mở rộng")},
      "backgrounds": {"none": ("None", "Không"), "neutral": ("Neutral", "Trung tính"), "soft": ("Soft", "Nhạt"), "strong": ("Strong", "Đậm"), "image": ("Image", "Ảnh")},
      "uploadImage": ("Upload image", "Tải ảnh lên"), "changeImage": ("Change image", "Đổi ảnh"), "overlay": ("Overlay %", "Lớp phủ %"), "focal": ("Focal point X / Y %", "Điểm lấy nét X / Y %"),
      "hideTitle": ("Hide the site title", "Ẩn tên site"), "logo": ("Site logo", "Logo site"), "removeLogo": ("Remove logo", "Bỏ logo"),
      "navigation": ("Navigation", "Điều hướng"), "horizontal": ("Horizontal", "Ngang"), "vertical": ("Vertical", "Dọc"),
      "cascading": ("Cascading menu", "Menu xếp tầng"), "mega": ("Mega menu", "Menu lớn"), "menuStyle": ("Menu style", "Kiểu menu"), "hideNavigation": ("Hide navigation", "Ẩn điều hướng"),
      "footer": ("Footer", "Chân trang"), "footerEnabled": ("Show the footer", "Hiện chân trang"), "footerSimple": ("Simple", "Đơn giản"), "footerExtended": ("Extended", "Mở rộng"),
      "footerName": ("Name shown in the footer", "Tên hiện ở chân trang"), "footerLogo": ("Footer logo", "Logo chân trang"),
      "fonts": ("Fonts", "Phông chữ"), "fontPackage": ("Font package", "Bộ phông chữ"), "headingFont": ("Heading font of the organisation", "Phông tiêu đề của tổ chức"),
      "bodyFont": ("Text font of the organisation", "Phông nội dung của tổ chức"), "fontUnavailable": ("A font you can't open", "Phông bạn không mở được"),
      "fontsFromHub": ("This site shows the fonts of its hub.", "Site này dùng phông chữ của hub."),
      "fontSampleHeading": ("Heading sample", "Tiêu đề mẫu"), "fontSampleText": ("This is how the text of the site looks.", "Đây là cách chữ của site hiển thị: ăn quả nhớ kẻ trồng cây."),
      "fontPackages": {"default": ("Standard", "Tiêu chuẩn"), "serif_headings": ("Serif headings", "Tiêu đề có chân"), "serif": ("Serif", "Có chân"), "modern": ("Modern", "Hiện đại"),
        "classic": ("Classic", "Cổ điển"), "wide": ("Wide, easy to read", "Rộng, dễ đọc"), "technical": ("Technical headings", "Tiêu đề kiểu kỹ thuật")},
    },
    "regional": {
      "locale": ("Date and number format", "Định dạng ngày và số"), "firstDay": ("First day of the week", "Ngày đầu tuần"), "time24": ("24-hour clock", "Đồng hồ 24 giờ"),
      "workDays": ("Work week", "Ngày làm việc"), "workStart": ("Work day starts", "Giờ bắt đầu"), "workEnd": ("Work day ends", "Giờ kết thúc"),
      "defaultLanguage": ("Default language", "Ngôn ngữ mặc định"), "translations": ("Languages pages can be translated into", "Ngôn ngữ dịch trang"),
      "translationsHint": ("Pages, navigation and the site title can then be translated.", "Trang, điều hướng và tên site dịch được sang các ngôn ngữ này."),
      "titleIn": ("Site title in {{language}}", "Tên site bằng {{language}}"),
      "days": {"0": ("Sunday", "Chủ nhật"), "1": ("Monday", "Thứ hai"), "2": ("Tuesday", "Thứ ba"), "3": ("Wednesday", "Thứ tư"), "4": ("Thursday", "Thứ năm"),
               "5": ("Friday", "Thứ sáu"), "6": ("Saturday", "Thứ bảy")},
    },
    "settings": {
      "title": ("Site settings", "Cài đặt site"), "saved": ("Saved", "Đã lưu"), "info": ("Site information", "Thông tin site"), "look": ("Change the look", "Giao diện"),
      "navigation": ("Navigation", "Điều hướng"), "footerNavigation": ("Footer", "Chân trang"), "regional": ("Regional and languages", "Vùng và ngôn ngữ"),
      "templates": ("Site templates", "Mẫu site"), "members": ("Members", "Thành viên"), "permissions": ("Permissions", "Quyền"), "sharing": ("Sharing", "Chia sẻ"), "danger": ("Address, lock, delete", "Địa chỉ, khoá, xoá"),
      "privacyHint": ("Public: everyone in the organisation can read the site (guests excluded).", "Công khai: mọi người trong tổ chức đọc được site (trừ khách ngoài)."),
      "classification": ("Classification label", "Nhãn phân loại"),
      "membersHint": ("Owners manage the site, members edit, visitors read.", "Chủ sở hữu quản lý site, thành viên sửa nội dung, khách xem chỉ đọc."),
      "manageMembers": ("Manage members", "Quản lý thành viên"),
    },
    "templateRuns": {
      "choose": ("Choose a template", "Chọn mẫu"), "apply": ("Apply template", "Áp mẫu"), "applied": ("Template applied", "Đã áp mẫu"),
      "appliedWithErrors": ("Template applied with errors — see the log", "Đã áp mẫu, có lỗi — xem nhật ký"),
      "template": ("Template", "Mẫu"), "version": ("Version", "Phiên bản"), "status": ("Result", "Kết quả"), "when": ("When", "Lúc"),
      "action": ("Action", "Hành động"), "target": ("Target", "Đối tượng"), "outcome": ("Outcome", "Kết quả"), "message": ("Message", "Ghi chú"),
      "statuses": {"running": ("Running", "Đang chạy"), "succeeded": ("Succeeded", "Thành công"), "failed": ("Failed", "Có lỗi")},
      "outcomes": {"done": ("Done", "Đã làm"), "skipped": ("Skipped (exists)", "Bỏ qua (đã có)"), "failed": ("Failed", "Lỗi")},
      "verbs": {"createLibrary": ("Create library", "Tạo thư viện"), "createFolder": ("Create folder", "Tạo thư mục"), "addLibraryColumn": ("Add column", "Thêm cột"),
                "applyTheme": ("Apply theme", "Áp chủ đề"), "setHeader": ("Set header", "Đặt đầu trang"), "setFooter": ("Set footer", "Đặt chân trang"),
                "setRegional": ("Set regional settings", "Đặt cài đặt vùng"), "addNavigationLink": ("Add navigation link", "Thêm liên kết điều hướng"),
                "createPage": ("Create page", "Tạo trang"), "setHomePage": ("Set up home page", "Dựng trang chủ"), "createList": ("Create list", "Tạo danh sách"),
                "addListColumn": ("Add list column", "Thêm cột danh sách"), "joinHubSite": ("Join hub", "Gắn vào hub")},
    },
    "admin": {
      "address": ("Site address", "Địa chỉ site"),
      "addressHint": ("Administrators only. The old address keeps redirecting to the new one. Hub sites and locked sites keep their address.",
                      "Chỉ quản trị viên. Địa chỉ cũ tiếp tục chuyển hướng sang địa chỉ mới. Site hub và site đang khoá không đổi được địa chỉ."),
      "changeAddress": ("Change address", "Đổi địa chỉ"), "addressChanged": ("Address changed", "Đã đổi địa chỉ"),
      "lock": ("Lock", "Khoá site"), "lockSaved": ("Lock saved", "Đã lưu trạng thái khoá"),
      "lockStates": {"none": ("Unlocked", "Không khoá"), "read_only": ("Read only", "Chỉ đọc"), "no_access": ("No access", "Không truy cập")},
      "delete": ("Delete site", "Xoá site"), "deleted": ("Site deleted", "Đã xoá site"),
      "deleteHint": ("The site goes to the trash with all its content. Administrators can restore it for 93 days; its address stays reserved.",
                     "Site cùng toàn bộ nội dung vào thùng rác. Quản trị viên khôi phục được trong 93 ngày; địa chỉ site vẫn được giữ."),
      "deleteTitle": ("Delete the site \"{{name}}\"?", "Xoá site \"{{name}}\"?"),
    },
    "requests": {
      "mine": ("My site requests", "Yêu cầu tạo site của tôi"), "pendingTitle": ("Site requests to review", "Yêu cầu tạo site chờ duyệt"),
      "hint": ("Requests made when the organisation approves new sites.", "Yêu cầu tạo khi tổ chức bắt duyệt site mới."),
      "requester": ("Requested by", "Người yêu cầu"), "createdAt": ("Requested", "Ngày gửi"), "status": ("Status", "Trạng thái"), "note": ("Note", "Ghi chú"),
      "approve": ("Approve", "Duyệt"), "reject": ("Reject", "Từ chối"), "cancel": ("Cancel request", "Huỷ yêu cầu"),
      "approved": ("Request approved: the site was created", "Đã duyệt: site đã được tạo"), "rejected": ("Request rejected", "Đã từ chối yêu cầu"),
      "cancelled": ("Request cancelled", "Đã huỷ yêu cầu"),
      "approveTitle": ("Approve \"{{name}}\"?", "Duyệt site \"{{name}}\"?"), "rejectTitle": ("Reject \"{{name}}\"?", "Từ chối site \"{{name}}\"?"),
      "statuses": {"pending": ("Waiting", "Chờ duyệt"), "approved": ("Approved", "Đã duyệt"), "rejected": ("Rejected", "Từ chối"), "cancelled": ("Cancelled", "Đã huỷ")},
    },
    "contents": {
      "title": ("Site contents", "Nội dung site"), "trash": ("Recycle bin", "Thùng rác"), "usage": ("{{used}} of {{quota}} used", "Đã dùng {{used}} / {{quota}}"), "storageMetrics": ("Storage metrics", "Dung lượng theo thư mục"),
      "name": ("Name", "Tên"), "kind": ("Type", "Loại"), "documentLibrary": ("Document library", "Thư viện tài liệu"), "items": ("Items", "Mục"),
      "size": ("Size", "Dung lượng"), "modified": ("Modified", "Sửa lần cuối"),
    },
    "home": {"documents": ("Documents", "Tài liệu")},
    "locked": {"title": ("This site is locked", "Site đang bị khoá"),
               "hint": ("An administrator has closed it. Nobody can open it for now.", "Quản trị viên đã đóng site: hiện không ai truy cập được.")},
    "notFound": {"title": ("Site not found", "Không tìm thấy site"),
                 "hint": ("It does not exist or you do not have access.", "Site không tồn tại hoặc bạn không có quyền truy cập.")},
  },
}


import sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from locales_pages import PAGES  # noqa: E402
from locales_lists import LISTS, PAGES_EXTRA  # noqa: E402
from locales_news import NEWS, PAGES_EXTRA_NEWS  # noqa: E402
from locales_hubs import HUBS  # noqa: E402
from locales_taxonomy import TAXONOMY  # noqa: E402
from locales_search import SEARCH  # noqa: E402
from locales_analytics import ANALYTICS  # noqa: E402
from locales_admin import PAGES_EXTRA_EXT, SITE_ADMIN  # noqa: E402
from locales_blueid import BLUE_OFFICE, BLUEID, PICKER, PLATFORM  # noqa: E402
from locales_feedback import FEEDBACK, NPS  # noqa: E402
from locales_siteapp import SITE_APP  # noqa: E402
from locales_viewers import FILE_VIEWERS  # noqa: E402

for extras in (PAGES_EXTRA, PAGES_EXTRA_NEWS, PAGES_EXTRA_EXT):
    for group, extra in extras.items():
        PAGES.setdefault(group, {}).update(extra)
L["pages"] = PAGES
L["lists"] = LISTS
L["news"] = NEWS
L["hubs"] = HUBS
L["taxonomy"] = TAXONOMY
L["siteSearch"] = SEARCH
L["analytics"] = ANALYTICS
L["siteAdmin"] = SITE_ADMIN
L["blueId"] = BLUEID
L["platform"] = PLATFORM
L["picker"] = PICKER
L["blueOffice"] = BLUE_OFFICE
L["feedback"] = FEEDBACK
L["nps"] = NPS
L["fileViewers"] = FILE_VIEWERS
L["siteApp"] = SITE_APP


def split(node, idx):
    return {k: (split(v, idx) if isinstance(v, dict) else v[idx]) for k, v in node.items()}


here = os.path.dirname(os.path.abspath(__file__))
for idx, lang in enumerate(["en", "vi"]):
    with open(os.path.join(here, "..", "src", "locales", f"{lang}.sites.json"), "w", encoding="utf-8") as f:
        json.dump(split(L, idx), f, ensure_ascii=False, indent=2)
        f.write("\n")
