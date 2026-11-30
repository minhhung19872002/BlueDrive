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
