/** Help inside the app (OD-019). `[[key]]` prints the interface's own label for that key, so an article never names a button that is called something else. */
export interface HelpText {
  title: string
  /** Steps or facts, one line each. */
  lines: string[]
}

export interface HelpArticle {
  id: string
  /** The screens where this article comes first (path prefixes). */
  screens: string[]
  /** "Take me there". */
  open?: string
  /** Shown only with a BlueSite licence. */
  sites?: boolean
  en: HelpText
  vi: HelpText
}

export const HELP_ARTICLES: HelpArticle[] = [
  {
    id: 'upload',
    screens: ['/my-drive', '/workspaces/'],
    open: '/my-drive',
    en: {
      title: 'Upload files and folders',
      lines: [
        'Drag files or folders from your computer into the window, or choose [[header.new]] › [[drive.uploadFiles]] or [[drive.uploadFolder]].',
        'The queue at the bottom right shows progress. Pause, resume or retry there; a large file goes on where it stopped.',
        'Programs such as .exe and files whose content does not match their extension are refused.',
      ],
    },
    vi: {
      title: 'Tải tệp và thư mục lên',
      lines: [
        'Kéo tệp hoặc thư mục từ máy tính vào cửa sổ, hoặc chọn [[header.new]] › [[drive.uploadFiles]] hay [[drive.uploadFolder]].',
        'Hàng đợi ở góc phải dưới cho biết tiến độ. Tạm dừng, tiếp tục hoặc thử lại ở đó; tệp lớn chạy tiếp từ chỗ dừng.',
        'Tệp chương trình như .exe và tệp có nội dung không khớp đuôi bị từ chối.',
      ],
    },
  },
  {
    id: 'organize',
    screens: ['/my-drive', '/starred', '/workspaces/'],
    open: '/my-drive',
    en: {
      title: 'Move, copy, rename and star',
      lines: [
        'Right-click a file or folder for the menu: [[actions.rename]], [[actions.copyTo]], [[actions.moveTo]], [[actions.star]].',
        'Tick the boxes at the start of the rows to work on several at once, or drag them onto a folder to move them.',
        'Keyboard: F2 renames, Del deletes, Ctrl+C or Ctrl+X then Ctrl+V copies or moves into the open folder.',
        'What you star is listed under [[menu.starred]].',
      ],
    },
    vi: {
      title: 'Di chuyển, sao chép, đổi tên, gắn sao',
      lines: [
        'Bấm chuột phải vào tệp hoặc thư mục để mở menu: [[actions.rename]], [[actions.copyTo]], [[actions.moveTo]], [[actions.star]].',
        'Tích ô đầu dòng để làm với nhiều mục cùng lúc, hoặc kéo chúng vào một thư mục để di chuyển.',
        'Bàn phím: F2 đổi tên, Del xoá, Ctrl+C hoặc Ctrl+X rồi Ctrl+V để sao chép hoặc di chuyển vào thư mục đang mở.',
        'Mục đã gắn sao nằm ở [[menu.starred]].',
      ],
    },
  },
  {
    id: 'share',
    screens: ['/shared-by-me', '/my-drive', '/files/'],
    open: '/shared-by-me',
    en: {
      title: 'Share with people',
      lines: [
        'Right-click the file or folder › [[actions.share]], then type a person, a group or a unit and choose the permission level.',
        'You can set the day the access ends. People are told in BlueDrive and by email when [[sharing.people.notify]] is on.',
        'To take access back, open the same dialog, choose [[sharing.people.remove]] beside the name and save.',
        'Everything you share is listed under [[menu.sharedByMe]].',
      ],
    },
    vi: {
      title: 'Chia sẻ với người khác',
      lines: [
        'Bấm chuột phải vào tệp hoặc thư mục › [[actions.share]], gõ tên người, nhóm hoặc đơn vị rồi chọn cấp quyền.',
        'Có thể đặt ngày hết hạn. Người nhận được báo trong BlueDrive và qua email khi bật [[sharing.people.notify]].',
        'Muốn thu lại quyền: mở lại hộp thoại đó, chọn [[sharing.people.remove]] cạnh tên rồi lưu.',
        'Mọi thứ bạn đang chia sẻ nằm ở [[menu.sharedByMe]].',
      ],
    },
  },
  {
    id: 'link',
    screens: ['/shared-by-me', '/files/'],
    en: {
      title: 'Send a link',
      lines: [
        'In the share dialog, [[sharing.copyLink]] copies the address of the file. By itself it gives nobody new access.',
        'Under [[sharing.generalAccess]] choose who can open it: [[sharing.people.restricted]], [[sharing.people.organization]] or [[sharing.people.anyone]]. Your organisation may not allow the last one.',
        'Set an expiry date in [[sharing.linkSettings]], or stop a link with [[sharing.revoke]].',
      ],
    },
    vi: {
      title: 'Gửi liên kết',
      lines: [
        'Trong hộp thoại chia sẻ, [[sharing.copyLink]] chép địa chỉ của tệp. Riêng địa chỉ này không cấp thêm quyền cho ai.',
        'Ở [[sharing.generalAccess]] chọn ai mở được: [[sharing.people.restricted]], [[sharing.people.organization]] hoặc [[sharing.people.anyone]]. Tổ chức của bạn có thể không cho dùng mức cuối.',
        'Đặt ngày hết hạn ở [[sharing.linkSettings]], hoặc ngừng liên kết bằng [[sharing.revoke]].',
      ],
    },
  },
  {
    id: 'request-files',
    screens: ['/my-drive'],
    en: {
      title: 'Collect files from others',
      lines: [
        'Right-click a folder › [[fileRequest.menu]] and create the link.',
        'Whoever has the link can add files to that folder but sees nothing in it.',
      ],
    },
    vi: {
      title: 'Nhận tệp từ người khác',
      lines: [
        'Bấm chuột phải vào một thư mục › [[fileRequest.menu]] rồi tạo liên kết.',
        'Người có liên kết gửi được tệp vào thư mục đó nhưng không thấy gì bên trong.',
      ],
    },
  },
  {
    id: 'no-access',
    screens: ['/access-requests', '/shared'],
    open: '/access-requests',
    en: {
      title: 'You need access to a file',
      lines: [
        'Open the address you were given: BlueDrive offers to send a request to whoever manages the file.',
        'Answers to your requests are under [[menu.accessRequests]] › [[accessRequests.mine]]. Requests waiting for you are under [[accessRequests.toDecide]].',
        'A request nobody answers ends after 30 days.',
      ],
    },
    vi: {
      title: 'Bạn chưa có quyền với một tệp',
      lines: [
        'Mở địa chỉ bạn nhận được: BlueDrive cho bạn gửi yêu cầu tới người quản lý tệp.',
        'Kết quả nằm ở [[menu.accessRequests]] › [[accessRequests.mine]]. Yêu cầu chờ bạn trả lời nằm ở [[accessRequests.toDecide]].',
        'Yêu cầu không ai trả lời hết hạn sau 30 ngày.',
      ],
    },
  },
  {
    id: 'versions',
    screens: ['/files/'],
    en: {
      title: 'Go back to an earlier version',
      lines: [
        'Open the file and choose the [[info.versions]] tab: who changed it, when, and how large it was.',
        'Restoring an old version adds it as the newest one, so nothing is lost.',
        'Old versions use storage: [[menu.storage]] shows how much, and [[storagePage.prune]] removes them.',
      ],
    },
    vi: {
      title: 'Quay lại phiên bản cũ',
      lines: [
        'Mở tệp rồi chọn thẻ [[info.versions]]: ai sửa, lúc nào, dung lượng bao nhiêu.',
        'Khôi phục một phiên bản cũ là thêm nó thành bản mới nhất, nên không mất gì.',
        'Phiên bản cũ có chiếm dung lượng: [[menu.storage]] cho biết bao nhiêu, và [[storagePage.prune]] xoá chúng.',
      ],
    },
  },
  {
    id: 'trash',
    screens: ['/trash', '/restore'],
    open: '/trash',
    en: {
      title: 'Get deleted files back',
      lines: [
        'Open [[menu.trash]], tick the files and choose [[trash.restore]]: they return to their folder with their sharing.',
        'Many files deleted, overwritten or damaged? [[restore.open]] takes everything back to a moment in the last 30 days. You see what will change first.',
      ],
    },
    vi: {
      title: 'Lấy lại tệp đã xoá',
      lines: [
        'Mở [[menu.trash]], tích các tệp rồi chọn [[trash.restore]]: tệp về thư mục cũ, giữ nguyên chia sẻ.',
        'Nhiều tệp bị xoá, ghi đè hoặc hỏng? [[restore.open]] đưa tất cả về một thời điểm trong 30 ngày qua, và cho bạn xem trước những gì sẽ đổi.',
      ],
    },
  },
  {
    id: 'office',
    screens: ['/files/'],
    en: {
      title: 'Edit Word, Excel and PowerPoint together',
      lines: [
        'Create a document from [[header.new]], or open one: it is edited in the browser.',
        'Everyone with edit access can work in it at the same time and sees the others typing.',
        'Your work is saved as you go. A new version is kept when the last person closes the document.',
      ],
    },
    vi: {
      title: 'Cùng soạn Word, Excel, PowerPoint',
      lines: [
        'Tạo tài liệu từ [[header.new]], hoặc mở một tài liệu có sẵn: bạn soạn ngay trong trình duyệt.',
        'Mọi người có quyền sửa cùng soạn được một lúc và thấy nhau đang gõ.',
        'Bài được lưu liên tục. Khi người cuối cùng đóng tài liệu thì có một phiên bản mới.',
      ],
    },
  },
  {
    id: 'search',
    screens: ['/search', '/'],
    open: '/search',
    en: {
      title: 'Find a file',
      lines: [
        'Type in the box at the top. Accents do not matter, and the text inside documents is searched too.',
        '[[menu.search]] narrows by type, person, date, size, tag or group, and saves a set of filters for next time.',
        'Text in pictures and scanned PDFs is searched too, some minutes after the upload.',
      ],
    },
    vi: {
      title: 'Tìm một tệp',
      lines: [
        'Gõ vào ô ở đầu trang. Có dấu hay không dấu đều được, và nội dung bên trong tài liệu cũng được tìm.',
        '[[menu.search]] lọc theo loại, người, ngày, dung lượng, thẻ hoặc nhóm, và lưu bộ lọc để dùng lại.',
        'Chữ trong ảnh và PDF quét cũng tìm được, sau khi tải lên ít phút.',
      ],
    },
  },
  {
    id: 'photos',
    screens: ['/photos'],
    open: '/photos',
    en: {
      title: 'Photos and albums',
      lines: [
        '[[menu.photos]] shows every picture and video of your drive by the day it was taken. [[photos.jump]] goes straight to a month.',
        'Tick pictures and choose [[photos.addToAlbum]]. They stay in their folders.',
        'Share an album and people also see the pictures you add later.',
      ],
    },
    vi: {
      title: 'Ảnh và album',
      lines: [
        '[[menu.photos]] hiện mọi ảnh và video trong Drive của bạn theo ngày chụp. [[photos.jump]] nhảy thẳng tới một tháng.',
        'Tích ảnh rồi chọn [[photos.addToAlbum]]. Ảnh vẫn nằm ở thư mục cũ.',
        'Chia sẻ một album thì người nhận thấy cả ảnh bạn thêm sau.',
      ],
    },
  },
  {
    id: 'storage',
    screens: ['/storage'],
    open: '/storage',
    en: {
      title: 'Free up storage',
      lines: [
        '[[menu.storage]] lists your files from the largest, with the space their old versions take.',
        'Choose [[storagePage.prune]] to keep only the current version, or delete files you no longer need.',
        'Files in the trash still count until they are permanently deleted: by default 93 days after you delete them.',
      ],
    },
    vi: {
      title: 'Giải phóng dung lượng',
      lines: [
        '[[menu.storage]] xếp tệp của bạn từ lớn tới nhỏ, kèm phần các phiên bản cũ chiếm.',
        'Chọn [[storagePage.prune]] để chỉ giữ bản hiện tại, hoặc xoá tệp không cần nữa.',
        'Tệp trong thùng rác vẫn tính dung lượng cho tới khi bị xoá vĩnh viễn: mặc định 93 ngày sau khi bạn xoá.',
      ],
    },
  },
  {
    id: 'groups',
    screens: ['/workspaces'],
    open: '/workspaces',
    en: {
      title: 'Work in a group',
      lines: [
        'Files of a group belong to the group, not to the person who added them. [[menu.workspaces]] lists the groups you are in.',
        'Whoever manages the group adds members and gives each a role.',
        'Use a group often? [[drive.quickAccess.pin]] keeps it in the menu on the left.',
      ],
    },
    vi: {
      title: 'Làm việc trong nhóm',
      lines: [
        'Tệp của nhóm thuộc về nhóm, không thuộc người đã thêm nó. [[menu.workspaces]] liệt kê các nhóm bạn tham gia.',
        'Người quản lý nhóm thêm thành viên và chọn vai trò cho từng người.',
        'Hay dùng một nhóm? [[drive.quickAccess.pin]] giữ nó ở menu bên trái.',
      ],
    },
  },
  {
    id: 'desktop',
    screens: ['/desktop-app', '/devices'],
    open: '/desktop-app',
    en: {
      title: 'Your files on your computer',
      lines: [
        'Get the app from your account menu › [[header.desktopApp]]. Your files then show in File Explorer and stay in step with BlueDrive.',
        'In a folder or a group, [[drive.sync.button]] opens it in the BlueDrive folder on this computer (shown when your organization offers a recent version of the app).',
        'Lost a computer? Open [[header.myDevices]]: [[devices.revoke]] signs it out, [[devices.wipe]] also removes the synced files from it.',
      ],
    },
    vi: {
      title: 'Tệp của bạn trên máy tính',
      lines: [
        'Tải ứng dụng ở menu tài khoản › [[header.desktopApp]]. Tệp của bạn hiện trong File Explorer và luôn khớp với BlueDrive.',
        'Ở một thư mục hoặc nhóm, [[drive.sync.button]] mở nó trong thư mục BlueDrive trên máy này (nút hiện khi tổ chức có bản ứng dụng đủ mới).',
        'Mất máy tính? Mở [[header.myDevices]]: [[devices.revoke]] đăng xuất máy đó, [[devices.wipe]] còn xoá các tệp đã đồng bộ trên máy.',
      ],
    },
  },
  {
    id: 'notifications',
    screens: ['/profile'],
    open: '/profile',
    en: {
      title: 'Choose what you are told about',
      lines: [
        'Account menu › [[header.profile]] › [[profile.notifications.title]]: choose what comes by email.',
        'To follow a folder, open it and choose [[drive.alert.title]] above the files.',
      ],
    },
    vi: {
      title: 'Chọn điều bạn muốn được báo',
      lines: [
        'Menu tài khoản › [[header.profile]] › [[profile.notifications.title]]: chọn thông báo nào gửi qua email.',
        'Muốn theo dõi một thư mục, mở thư mục rồi chọn [[drive.alert.title]] phía trên danh sách tệp.',
      ],
    },
  },
  {
    id: 'sites',
    screens: ['/sites'],
    open: '/sites',
    sites: true,
    en: {
      title: 'Sites, pages and news',
      lines: [
        '[[sites.start.title]] shows the sites you follow and use most. [[sites.create.button]] starts a new one; your organisation may ask for approval first.',
        'On a site, [[pages.list.new]] opens the editor. Add sections and blocks, then publish; until then only editors see the draft.',
      ],
    },
    vi: {
      title: 'Site, trang và tin tức',
      lines: [
        '[[sites.start.title]] hiện các site bạn theo dõi và hay dùng. [[sites.create.button]] tạo site mới; tổ chức của bạn có thể cần duyệt trước.',
        'Trong một site, [[pages.list.new]] mở trình soạn. Thêm phần và khối rồi xuất bản; trước lúc đó chỉ người sửa thấy bản nháp.',
      ],
    },
  },
  {
    id: 'lists',
    screens: ['/lists'],
    open: '/lists',
    sites: true,
    en: {
      title: 'Lists',
      lines: [
        '[[lists.recent.title]] › [[lists.create.title]] makes a list of your own: blank, from a template, or from an Excel or CSV file.',
        'It is yours alone until you share it: open the list › [[lists.settings.title]] › [[lists.settings.permissions]].',
        'A list for a team belongs on its site: open the site › its contents › [[lists.create.title]].',
      ],
    },
    vi: {
      title: 'Danh sách',
      lines: [
        '[[lists.recent.title]] › [[lists.create.title]] tạo danh sách của riêng bạn: trống, theo mẫu, hoặc từ tệp Excel hay CSV.',
        'Chỉ mình bạn thấy cho tới khi chia sẻ: mở danh sách › [[lists.settings.title]] › [[lists.settings.permissions]].',
        'Danh sách của cả nhóm nên nằm trên site của nhóm: mở site › nội dung site › [[lists.create.title]].',
      ],
    },
  },
]
