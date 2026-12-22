import { chromium } from "playwright";
import assert from "node:assert/strict";
export async function browserTest(base) {
  const browser = await chromium.launch({ channel: "msedge", headless: true });
  const page = await browser.newPage({
    viewport: { width: 1280, height: 820 },
  });
  const errors = [];
  page.on("pageerror", (e) => {
    errors.push(e.message);
    console.error(e.message);
  });
  page.on("response", (r) => {
    if (!r.ok()) console.log(r.status(), r.url());
  });
  page.setDefaultTimeout(5000);
  const cmd = (s) =>
    page
      .locator('[data-cmd="' + s + '"]:visible')
      .first()
      .click();
  const fill = (name, value) => page.fill("dialog [name=" + name + "]", value);
  const submit = async () => {
    await page.click("dialog button.primary.wide");
    await page.waitForSelector("dialog", { state: "hidden" });
  };
  try {
    await page.goto(base);
    await page.waitForSelector(".auth");
    await page.evaluate(() => document.fonts.ready);
    await page.screenshot({ path: "login.png" });
    await cmd("demo");
    await page.waitForSelector(".card");
    await page.screenshot({ path: "home.png" });
    assert.equal(await page.locator(".card").count(), 3);
    console.log("20 seed PASS");
    await page.locator(".card").first().click();
    await cmd("activity");
    await fill("name", "Đi thuyền");
    await submit();
    await page.waitForSelector(".warning");
    await cmd("up:1");
    await cmd("suggest");
    await cmd("idea:0");
    await fill("name", "Gợi ý mới");
    await submit();
    await cmd("tab:1");
    await cmd("discover");
    await page.fill("#query", "pho thin");
    await cmd("saveplace:5");
    await page.waitForSelector("text=Phở Thìn");
    await cmd("tab:2");
    await cmd("expense");
    await fill("amount", "5000000");
    await submit();
    await page.waitForSelector(".warning");
    await cmd("tab:3");
    await cmd("pack");
    await fill("name", "Áo mưa");
    await submit();
    await cmd("check:2");
    await page.waitForSelector('.panel h2:has-text("2/3")');
    await cmd("tab:4");
    await cmd("upload");
    await page.setInputFiles("dialog input", "wwwroot/bay.jpg");
    await submit();
    await page.waitForSelector("text=bay.jpg");
    await cmd("tab:0");
    await page.setViewportSize({ width: 390, height: 844 });
    await page.screenshot({ path: "mobile.png", fullPage: true });
    for (let i = 0; i < 5; i++) {
      await cmd("tab:" + i);
      await page.waitForTimeout(150);
      assert(
        await page.evaluate(
          () => document.documentElement.scrollWidth <= innerWidth,
        ),
        "mobile tab " + i,
      );
    }
    await cmd("tab:0");
    await page.evaluate(() => navigator.serviceWorker.ready.then(() => true));
    await page.context().setOffline(true);
    await page.waitForSelector(".offline");
    await page.reload();
    await page.waitForSelector("text=Đi thuyền");
    await page.context().setOffline(false);
    await page.waitForSelector("[data-cmd=activity]");
    console.log("19 offline PASS");
    await cmd("share");
    await fill("email", "invited@example.org");
    await page.click("dialog .primary.wide");
    const link = await page.locator("dialog input[readonly]").inputValue();
    const guest = await browser.newPage();
    guest.setDefaultTimeout(6000);
    await guest.goto(link);
    await guest.click("[data-cmd=register]");
    await guest.fill("[name=email]", "invited@example.org");
    await guest.fill("[name=password]", "LongPassword1");
    await guest.click(".primary.wide");
    await guest.waitForSelector(".detail");
    assert.equal(await guest.locator("[data-cmd=activity]").count(), 0);
    await guest.click("[data-cmd=profile]");
    await guest.click("[data-cmd=logout]");
    await guest.waitForSelector(".auth");
    console.log("15 invite UI PASS");
    await cmd("close");
    await cmd("home");
    await cmd("new");
    await fill("title", "Đi chơi");
    await fill("destination", "Huế");
    await submit();
    await page.waitForSelector('h1:has-text("Đi chơi")');
    await cmd("edit");
    await cmd("delete");
    await submit();
    await page.waitForSelector(".card");
    assert.equal(await page.locator(".card").count(), 3);
    console.log("03-04 UI PASS");
    assert.deepEqual(errors, []);
  } catch (e) {
    console.log((await page.locator("body").innerText()).slice(-600));
    throw e;
  } finally {
    await browser.close();
  }
}
