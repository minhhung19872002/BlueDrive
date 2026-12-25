# Step B8e: the platform's operators (administrators of the platform tenant) and the tenants they serve.
PLATFORM = {
    "menu": ("Organisations", "Tổ chức"),
    "title": ("Organisations on this platform", "Các tổ chức trên nền tảng"),
    "hint": ("Every organisation (BlueID tenant) BlueDrive serves. Only the platform's operators see this list; an organisation's administrators see their own organisation only.",
             "Mọi tổ chức (tenant BlueID) mà BlueDrive phục vụ. Chỉ người vận hành nền tảng thấy danh sách này; quản trị viên của một tổ chức chỉ thấy tổ chức của mình."),
    "id": ("Organisation id", "Mã tổ chức"),
    "name": ("Name", "Tên"),
    "siteName": ("BlueSite address", "Địa chỉ BlueSite"),
    "status": ("Status", "Trạng thái"),
    "statusActive": ("Active", "Đang hoạt động"),
    "statusSuspended": ("Suspended", "Tạm ngừng"),
    "statusDeleted": ("Deleted", "Đã xoá"),
    "created": ("First met", "Gặp lần đầu"),
    "provisioned": ("Provisioned", "Đã khởi tạo"),
    "notProvisioned": ("Not yet", "Chưa"),
    "users": ("Active people", "Người đang hoạt động"),
    "storage": ("Storage", "Dung lượng"),
    "platformTenant": ("Platform", "Nền tảng"),
    "settingTag": ("Platform", "Nền tảng"),
    "settingHint": ("The same for every organisation; only the platform's operators change it.",
                    "Giống nhau cho mọi tổ chức; chỉ người vận hành nền tảng sửa được."),
}

# Strings of the file picker other products open in a popup (BlueMail D2) — (English, Vietnamese). Used by sites-locales.py.
PICKER = {
    "title": ("Choose files from BlueDrive", "Chọn tệp từ BlueDrive"),
    "myDrive": ("My drive", "Drive của tôi"),
    "recent": ("Recent", "Gần đây"),
    "shared": ("Shared with me", "Được chia sẻ với tôi"),
    "root": ("My drive", "Drive của tôi"),
    "empty": ("Nothing here.", "Không có gì ở đây."),
    "select": ("Select", "Chọn"),
    "selectCount": ("Select ({{count}})", "Chọn ({{count}})"),
    "cancel": ("Cancel", "Huỷ"),
    "originRefused": ("This page can only be opened from an allowed Blue application.", "Trang này chỉ mở được từ một ứng dụng Blue được phép."),
    "noOpener": ("Open this page from the application that asks for a file.", "Hãy mở trang này từ ứng dụng cần chọn tệp."),
    "signInTitle": ("Sign in to BlueDrive", "Đăng nhập BlueDrive"),
    "signInHint": ("Sign in to choose your files; this window stays open.", "Đăng nhập để chọn tệp của bạn; cửa sổ này vẫn giữ nguyên."),
    "signIn": ("Sign in", "Đăng nhập"),
    "signedIn": ("Signed in. You can close this window.", "Đã đăng nhập. Bạn có thể đóng cửa sổ này."),
}

# Strings of BlueOffice opened through WOPI (BlueOffice docs/wopi-bluedrive.md) — (English, Vietnamese). Used by sites-locales.py.
BLUE_OFFICE = {
    "open": ("Open in BlueOffice", "Mở bằng BlueOffice"),
    "failed": ("BlueOffice could not open this file", "BlueOffice không mở được tệp này"),
    "editing": ("Open for editing in BlueOffice, so it is read-only here", "Đang được sửa trong BlueOffice, ở đây chỉ xem"),
    # "New" entries when BlueOffice creates the type (Blue naming: no Microsoft product names as labels).
    "menu_docx": ("BlueDoc document (.docx)", "Tài liệu BlueDoc (.docx)"),
    "menu_xlsx": ("BlueSheet spreadsheet (.xlsx)", "Bảng tính BlueSheet (.xlsx)"),
    "menu_pptx": ("BlueSlide presentation (.pptx)", "Bản trình chiếu BlueSlide (.pptx)"),
    "title_docx": ("New BlueDoc document in \"{{name}}\"", "Tài liệu BlueDoc mới trong \"{{name}}\""),
    "title_xlsx": ("New BlueSheet spreadsheet in \"{{name}}\"", "Bảng tính BlueSheet mới trong \"{{name}}\""),
    "title_pptx": ("New BlueSlide presentation in \"{{name}}\"", "Bản trình chiếu BlueSlide mới trong \"{{name}}\""),
}

# Strings of the sign-in through BlueID (docs/chuyen-sang-blueid.md, step B1) — (English, Vietnamese). Used by sites-locales.py.
BLUEID = {
    "signIn": ("Sign in with BlueID", "Đăng nhập bằng BlueID"),
    "redirecting": ("Taking you to BlueID to sign in…", "Đang chuyển tới BlueID để đăng nhập…"),
    "failed": ("Sign-in did not succeed: {{reason}}", "Đăng nhập không thành công: {{reason}}"),
    "retry": ("Try again", "Thử lại"),
    "managedAtBlueId": ("Your account, password and sessions are managed in BlueID.", "Tài khoản, mật khẩu và phiên đăng nhập được quản lý ở BlueID."),
    # Step B3: the directory comes from BlueID; BlueDrive keeps only the roles of people and groups.
    "managedUsers": ("People are managed in BlueID (accounts, units, groups, licences). Here you only choose their BlueDrive roles.",
                     "Người dùng được quản lý ở BlueID (tài khoản, đơn vị, nhóm, giấy phép). Ở đây chỉ chọn vai trò BlueDrive của họ."),
    "managedGroups": ("Groups and their members come from BlueID. Here you choose the BlueDrive roles every member of a group has.",
                      "Nhóm và thành viên lấy từ BlueID. Ở đây chọn vai trò BlueDrive mà mọi thành viên của nhóm có."),
    "managedUnits": ("Organisational units come from BlueID and are changed there.", "Đơn vị tổ chức lấy từ BlueID và được sửa ở BlueID."),
    "openPortal": ("Open BlueID", "Mở BlueID"),
    "roles": ("BlueDrive roles", "Vai trò BlueDrive"),
    "rolesOf": ("BlueDrive roles — {{name}}", "Vai trò BlueDrive — {{name}}"),
    "rolesHint": ("Administrator roles follow the Drive.Admin and Site.Admin roles given in BlueID.",
                  "Vai trò quản trị đi theo vai trò Drive.Admin và Site.Admin được gán ở BlueID."),
}
