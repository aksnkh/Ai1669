import { test, expect } from "@playwright/test";
test.beforeEach(async ({ page }) => {
  await page.route("**/dashboard/api/**", async (route) => {
    const key = new URL(route.request().url()).pathname.split("/").pop();
    switch (key) {
      case "live":
        return route.fulfill({
          headers: { "X-Test-Recording": "off" },
          json: [
            {
              id: "one",
              source: "۶۲۰",
              started: new Date().toISOString(),
              stage: "تکمیل شد",
              transcript: "گیراد",
              total: 2000,
              timing: { reused: true, finalMs: 1250, gaps: 0, gapTotalMs: 0 },
              status: "UnknownCity",
            },
          ],
        });
      case "city-coverage":
        return route.fulfill({
          json: {
            persistent: true,
            items: [
              { cityId: 3, cityName: "شیراز", isActive: false, deviceIds: [1] },
            ],
            devices: [
              { id: 1, name: "یخچال", active: true },
              { id: 2, name: "تلویزیون", active: true },
            ],
          },
        });
      case "cities":
        return route.fulfill({
          json: [{ cityName: "شیراز", cityId: 3, isActive: false }],
        });
      case "devices":
        return route.fulfill({
          json: {
            persistent: true,
            items: [{ id: 1, name: "یخچال", active: true }],
          },
        });
      case "device-corrections":
      case "corrections":
        return route.fulfill({ json: { persistent: false, items: [] } });
      case "speakers":
        return route.fulfill({
          json:
            route.request().method() === "PUT"
              ? route.request().postDataJSON()
              : {
                  ready: true,
                  persistent: true,
                  current: { voice: "nova", speed: 1.18, randomPerCall: false },
                },
        });
      case "preview":
        return route.fulfill({ body: "ID3", contentType: "audio/mpeg" });
      case "intros":
        return route.fulfill({
          json: {
            enabled: route.request().method() === "PUT",
            items: [{ index: 0, text: "یه لحظه لطف می‌کنین", ready: false }],
          },
        });
      default:
        return route.abort();
    }
  });
});
test("history opens a correction and preserves transcript", async ({
  page,
}) => {
  await page.goto("/#/history");
  await page.getByText("اصلاح شنیدار", { exact: true }).click();
  await expect(page.locator("input[name=heard]")).toHaveValue("گیراد");
  await page.locator("select").selectOption({ label: "شیراز" });
  const sent = page.waitForRequest((r) => r.method() === "POST");
  await page.getByText("ثبت اصلاح").click();
  const request = await sent;
  expect(request.headers()["x-dashboard"]).toBe("1");
  expect(request.postDataJSON()).toEqual({
    heard: "گیراد",
    cityId: 3,
    inSentences: false,
  });
  await expect(page.getByRole("status")).toContainText("ذخیره شد");
});
test("mobile navigation and first response toggle", async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 760 });
  await page.goto("/");
  await expect(page.locator("nav a")).toHaveCount(10);
  for (const link of await page.locator("nav a").all()) {
    await page.getByRole("button", { name: "منو", exact: true }).click();
    const name = await link.innerText();
    await link.click();
    await expect(page.locator("h1")).toHaveText(name);
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(375);
    if (name === "ابتدای پاسخ") {
      await page.getByRole("checkbox").click();
      await expect(page.getByRole("checkbox")).toBeChecked();
    }
  }
});
test("preview independently and save per-call voice settings", async ({
  page,
}) => {
  await page.goto("/#/speakers");
  await page.getByRole("button", { name: "نمونه onyx" }).click();
  await expect(page.locator("audio")).toBeVisible();
  await expect(page.getByRole("radio", { name: "nova" })).toBeChecked();
  await page.getByRole("radio", { name: "onyx" }).check();
  await page.getByRole("slider").press("ArrowLeft");
  await page.getByRole("checkbox").check();
  const save = page.waitForRequest((r) => r.method() === "PUT");
  await page.getByText("ذخیره تنظیمات", { exact: true }).click();
  expect((await save).postDataJSON()).toEqual({
    voice: "onyx",
    speed: 1.17,
    randomPerCall: true,
  });
  await expect(page.getByRole("status")).toContainText("ذخیره شد");
});
test("edit city and replace only its selected devices", async ({ page }) => {
  await page.route("**/dashboard/api/cities/3", (route) =>
    route.fulfill({ status: 204 }),
  );
  await page.goto("/#/cities");
  await page.getByText("ویرایش و انتخاب دستگاه").click();
  await page.getByLabel("پوشش شهر فعال است").check();
  await page.getByLabel("یخچال").uncheck();
  await page.getByLabel("تلویزیون").check();
  const sent = page.waitForRequest((r) => r.method() === "PUT");
  await page.getByText("ذخیره شهر").click();
  const req = await sent;
  expect(req.url()).toContain("/cities/3");
  expect(req.postDataJSON()).toEqual({
    cityName: "شیراز",
    isActive: true,
    deviceIds: [2],
  });
  await expect(page.getByRole("status")).toContainText("ذخیره شد");
});
test("device turn keeps city and hides city correction action", async ({
  page,
}) => {
  await page.route("**/dashboard/api/live", (route) =>
    route.fulfill({
      json: [
        {
          id: "two",
          source: "۶۲۰",
          stage: "تکمیل شد",
          started: new Date().toISOString(),
          city: "تهران",
          deviceTurn: true,
          device: "یخچال",
          transcript: "یخچالم خراب شده",
          status: "Active",
          total: 2600,
        },
      ],
    }),
  );
  await page.goto("/#/live");
  await expect(page.getByText("تهران", { exact: true })).toBeVisible();
  await expect(page.getByText("یخچال", { exact: true })).toBeVisible();
  await expect(page.getByText("اصلاح شنیدار", { exact: true })).toHaveCount(0);
  await page.getByText("اصلاح دستگاه", { exact: true }).click();
  await expect(page.locator("input[name=heard]")).toHaveValue(
    "یخچالم خراب شده",
  );
  await page.locator("input[name=heard]").fill("یخ جال");
  await page.locator("select").selectOption({ label: "یخچال" });
  const post = page.waitForRequest((r) => r.method() === "POST");
  await page.getByText("ثبت اصلاح", { exact: true }).click();
  const req = await post;
  expect(req.url()).toContain("/device-corrections");
  expect(req.postDataJSON()).toEqual({
    heard: "یخ جال",
    deviceId: 1,
    inSentences: false,
  });
  await expect(page.getByRole("status")).toContainText("ذخیره شد");
});
test("noisy mode settings and one device sample on mobile", async ({
  page,
}) => {
  let state = "off";
  const id = "81f32c96-5cb9-48e8-9110-e86719b028af";
  await page.setViewportSize({ width: 375, height: 800 });
  await page.route("**/dashboard/api/live", (route) =>
    route.fulfill({
      headers: { "X-620-Recording": state, "X-Test-Recording": "off" },
      json: [],
    }),
  );
  await page.route("**/dashboard/api/input620", (route) =>
    route.fulfill({
      json:
        route.request().method() === "PUT"
          ? route.request().postDataJSON()
          : { enabled: false, gainDb: 0, threshold: 0.65 },
    }),
  );
  await page.route("**/dashboard/api/sample620/device", (route) => {
    state = "device";
    return route.fulfill({ status: 204 });
  });
  await page.route("**/dashboard/api/sample620", (route) => {
    state = "off";
    return route.fulfill({ status: 204 });
  });
  await page.goto("/#/sample");
  await page.getByLabel("حالت محیط شلوغ").check();
  await page.getByRole("slider").first().press("ArrowRight");
  const saved = page.waitForRequest((r) => r.method() === "PUT");
  await page.getByText("ذخیره تنظیمات صدا").click();
  expect((await saved).postDataJSON()).toEqual({
    enabled: true,
    threshold: 0.66,
    gainDb: 0,
  });
  await expect(page.getByRole("status")).toContainText("تماس بعدی");
  await page.getByText("گرفتن نمونه ۶۲۰").click();
  await expect(page.getByText("لغو ضبط")).toBeVisible();
  state = id;
  await expect(page.locator("app-input620 audio")).toHaveCount(2);
  expect(
    await page.evaluate(() => document.documentElement.scrollWidth),
  ).toBeLessThanOrEqual(375);
  await page.getByText("حذف نمونه ۶۲۰").click();
  await expect(page.getByText("گرفتن نمونه ۶۲۰")).toBeVisible();
  await expect(page.locator("app-input620 audio")).toHaveCount(0);
});

test("620 timing breakdown", async ({ page }) => {
  await page.goto("/#/live");
  await page.getByText("جزئیات زمان‌بندی", { exact: false }).click();
  await expect(page.getByText("استفاده مجدد")).toBeVisible();
  await expect(page.locator("details")).toContainText("۱٫۲۵");
});

test("separate concurrent turns even with matching short IDs", async ({ page }) => {
  const turn = { source: "۶۲۰", stage: "تکمیل شد", started: new Date().toISOString() };
  await page.route("**/dashboard/api/live", route => route.fulfill({json: [
    {...turn, id:"a", callId:"A12345678", deviceTurn:true, transcript:"لباسشویی", replyAudioId:"ABCD"},
    {...turn, id:"b", callId:"B12345678", transcript:"کرج"},
    {...turn, id:"c", callId:"A12345678", transcript:"تهران"}
  ]}));
  await page.goto("/#/live");
  await page.getByText("نوبت‌های همین تماس", {exact:false}).click();
  const trace = page.locator("details").filter({hasText:"نوبت‌های همین تماس"});
  await expect(trace).toContainText("تهران");
  await expect(trace).toContainText("ABCD");
  await expect(trace).not.toContainText("کرج");
});
