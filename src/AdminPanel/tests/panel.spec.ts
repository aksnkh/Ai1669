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
              status: "UnknownCity",
            },
          ],
        });
      case "cities":
        return route.fulfill({
          json: [{ cityName: "شیراز", cityId: 3, isActive: false }],
        });
      case "devices":
      case "corrections":
        return route.fulfill({ json: { persistent: false, items: [] } });
      case "intros":
        return route.fulfill({
          json: {
            enabled: route.request().method() === "PUT",
            items: [{ index: 0, text: "میگما", ready: false }],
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
  await expect(page.locator("nav a")).toHaveCount(8);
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
