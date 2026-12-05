import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type Page,
} from "@playwright/test";
import {
  adminApi,
  MEMBERS,
  pageOf,
  releaseTestUser,
  testUser,
  type TestUser,
} from "./blueid";

/**
 * Spec 13.8 permission flows, end to end: request access then approval; breaking inheritance takes access away; an "Anyone" link opens
 * without signing in; "Chỉ xem" shows a watermark and no download; offboarding hands a Drive over with a report.
 * People are BlueID's (acme.test, signed in at BlueID); their files are created through the API and removed afterwards, their roles
 * restored.
 */
const stamp = Date.now().toString().slice(-6);
const PNG = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==",
  "base64",
);
let levels: Record<string, string> = {};
const users: TestUser[] = [];
let browserRef: Browser;
let adminRequest: APIRequestContext;

/** A BlueID person of the tenant, signed in, with exactly this BlueDrive role (their roles are restored afterwards). */
async function createUser(email: string, roleCode: string): Promise<TestUser> {
  const u = await testUser(browserRef, adminRequest, email, roleCode);
  users.push(u);
  return u;
}

async function upload(
  u: TestUser,
  name: string,
  buffer: Buffer,
  mimeType: string,
  folderId?: string,
): Promise<string> {
  const multipart: Record<
    string,
    string | { name: string; mimeType: string; buffer: Buffer }
  > = { file: { name, mimeType, buffer }, workspaceId: u.ws };
  if (folderId) multipart.folderId = folderId;
  const r = await u.person.api.post("/api/v1/files/upload", {
    multipart,
  });
  expect(r.ok(), await r.text()).toBeTruthy();
  return (await r.json()).fileId;
}

async function grant(
  owner: TestUser,
  itemId: string,
  to: TestUser,
  level: string,
) {
  const r = await owner.person.api.post(`/api/v1/items/${itemId}/permissions`, {
    data: {
      targets: [{ kind: "user", id: to.id }],
      levelId: levels[level],
      notify: false,
    },
  });
  expect(r.ok(), await r.text()).toBeTruthy();
}

/** The person's own browser page, already signed in at BlueID. */
async function loginPage(_browser: Browser, u: TestUser): Promise<Page> {
  return pageOf(u);
}

let owner: TestUser;
let other: TestUser;

test.beforeAll(async ({ baseURL, browser }) => {
  test.setTimeout(120_000);
  browserRef = browser;
  adminRequest = await adminApi(baseURL);
  owner = await createUser(MEMBERS[0], "bien_tap");
  other = await createUser(MEMBERS[1], "bien_tap");
  const all: { id: string; code: string }[] = await (
    await owner.person.api.get("/api/v1/permission-levels")
  ).json();
  levels = Object.fromEntries(all.map((l) => [l.code, l.id]));
});

test.afterAll(async () => {
  // Only what this run made: the people are real accounts of the test tenant.
  for (const u of users)
    await releaseTestUser(adminRequest, u, stamp, (n) =>
      n.startsWith("Dữ liệu từ "),
    );
  await adminRequest.dispose();
});

test("yêu cầu quyền truy cập rồi được duyệt", async ({ browser }) => {
  test.setTimeout(120_000);
  const name = `xin-quyen-${stamp}.txt`;
  const file = await upload(
    owner,
    name,
    Buffer.from("Nội dung cần xin quyền"),
    "text/plain",
  );
  const asker = await loginPage(browser, other);
  await asker.goto(`/request-access/${file}`);
  await expect(asker.getByText("Bạn cần quyền truy cập")).toBeVisible();
  await asker.getByRole("button", { name: "Gửi yêu cầu" }).click();
  await expect(
    asker.getByText(/đang chờ duyệt|Đã gửi yêu cầu/).first(),
  ).toBeVisible();

  const decider = await loginPage(browser, owner);
  await decider.goto("/access-requests");
  const row = decider.getByRole("row", { name: new RegExp(name) });
  await expect(row).toBeVisible({ timeout: 15_000 });
  await row.getByRole("button", { name: "Duyệt" }).click();
  await Promise.all([
    decider.waitForResponse((r) => r.url().includes("/decide") && r.ok()),
    decider.getByRole("dialog").getByRole("button", { name: "Duyệt" }).click(),
  ]);
  await asker.goto(`/files/${file}`);
  await expect(asker.getByText(name).first()).toBeVisible({ timeout: 15_000 });
  await asker.close();
  await decider.close();
});

test("ngắt kế thừa làm mất quyền được chia sẻ từ thư mục", async ({
  browser,
}) => {
  test.setTimeout(120_000);
  const folder = (
    await (
      await owner.person.api.post("/api/v1/folders", {
        data: { workspaceId: owner.ws, name: `Kế thừa ${stamp}` },
      })
    ).json()
  ).id;
  const name = `trong-thu-muc-${stamp}.txt`;
  const file = await upload(
    owner,
    name,
    Buffer.from("Kế thừa từ thư mục"),
    "text/plain",
    folder,
  );
  await grant(owner, folder, other, "viewer");
  const reader = await loginPage(browser, other);
  await reader.goto(`/files/${file}`);
  await expect(reader.getByText(name).first()).toBeVisible({ timeout: 15_000 });
  // The file stops inheriting without copying: the folder's share no longer reaches it, on every page.
  const broke = await owner.person.api.post(`/api/v1/items/${file}/inheritance?copy=false`);
  expect(broke.ok(), await broke.text()).toBeTruthy();
  await reader.goto(`/files/${file}`);
  await expect(
    reader
      .getByText(/Bạn cần quyền truy cập|không tồn tại|Không tìm thấy/i)
      .first(),
  ).toBeVisible({ timeout: 15_000 });
  expect(
    (
      await other.person.api.get(`/api/v1/files/${file}`)
    ).status(),
  ).toBe(404);
  const search = await (
    await other.person.api.get(`/api/v1/search?q=${encodeURIComponent(name)}`)
  ).json();
  expect(search.total).toBe(0);
  await reader.close();
});

test('liên kết "Bất kỳ ai" mở được không cần đăng nhập', async ({
  browser,
}) => {
  const name = `lien-ket-${stamp}.png`;
  const file = await upload(owner, name, PNG, "image/png");
  const link = await owner.person.api.post("/api/v1/share-links", {
    data: {
      resourceType: "file",
      resourceId: file,
      scope: "anyone",
      levelId: levels.viewer,
      allowDownload: true,
    },
  });
  expect(link.ok(), await link.text()).toBeTruthy();
  const ctx = await browser.newContext({
    storageState: { cookies: [], origins: [] },
  });
  const page = await ctx.newPage();
  await page.goto(`/s/${(await link.json()).token}`);
  await expect(page.getByText(name).first()).toBeVisible({ timeout: 15_000 });
  await ctx.close();
});

test('người "Chỉ xem" thấy hình mờ, không có nút tải xuống', async ({
  browser,
}) => {
  const name = `chi-xem-${stamp}.png`;
  const file = await upload(owner, name, PNG, "image/png");
  await grant(owner, file, other, "view_only");
  const page = await loginPage(browser, other);
  await page.goto(`/files/${file}`);
  await expect(page.getByText(name).first()).toBeVisible({ timeout: 15_000 });
  await expect(page.locator(".bd-watermark")).toBeVisible();
  await expect(page.getByRole("button", { name: /Tải xuống/ })).toHaveCount(0);
  await page.close();
});

test("nghỉ việc: bàn giao Drive cho người khác và lập biên bản", async ({
  page,
}) => {
  test.setTimeout(120_000);
  // Offboarding deactivates the person in BlueDrive only: their next BlueID sign-in turns them on again (docs/00 section 47).
  const leaver = await createUser(MEMBERS[3], "bien_tap");
  await upload(
    leaver,
    `ban-giao-${stamp}.txt`,
    Buffer.from("Bàn giao"),
    "text/plain",
  );
  await page.goto("/admin/offboarding");
  const pick = async (index: number, who: TestUser) => {
    await page.locator(".ant-select").nth(index).click();
    await page.keyboard.type(who.fullName);
    await page
      .locator(".ant-select-dropdown:visible")
      .getByText(who.fullName)
      .first()
      .click();
    await page.keyboard.press("Escape");
  };
  await pick(0, leaver);
  await expect(
    page.getByText(`Dữ liệu và quyền của ${leaver.fullName}`),
  ).toBeVisible({ timeout: 15_000 });
  await pick(1, owner);
  await page.getByRole("button", { name: "Bàn giao và vô hiệu hóa" }).click();
  await Promise.all([
    page.waitForResponse(
      (r) =>
        r.url().includes(`/admin/offboarding/${leaver.id}`) &&
        r.request().method() === "POST" &&
        r.ok(),
    ),
    page
      .locator(".ant-popconfirm")
      .getByRole("button", { name: /OK|Đồng ý/ })
      .click(),
  ]);
  await expect(
    page.getByText(`Biên bản bàn giao — ${leaver.fullName}`),
  ).toBeVisible();
  const items = (
    await (
      await owner.person.api.get(`/api/v1/workspaces/${owner.ws}/items?pageSize=100`)
    ).json()
  ).items;
  expect(
    items.some(
      (i: { name: string }) => i.name === `Dữ liệu từ ${leaver.fullName}`,
    ),
  ).toBeTruthy();
});
