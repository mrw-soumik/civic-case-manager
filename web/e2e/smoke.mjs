// End-to-end test through the browser: one request's full lifecycle as a resident, a supervisor
// and an agent, with axe-core (WCAG 2.1 A/AA) checks on every screen in light and dark mode.
// Needs the API and the web app running (see README). Exits 1 on any failure.
import { readFileSync } from "node:fs";
import puppeteer from "puppeteer-core";

const BASE = process.env.BASE_URL ?? "http://127.0.0.1:5173";
const PASSWORD = process.env.DEMO_PASSWORD ?? "demo";
const CHROME = process.env.CHROME_PATH ?? "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";
const SHOTS = process.env.SCREENSHOT_DIR; // optional: save a screenshot of each screen
const axeSource = readFileSync(new URL("../node_modules/axe-core/axe.min.js", import.meta.url), "utf8");

const browser = await puppeteer.launch({ executablePath: CHROME, headless: true, args: ["--no-sandbox"] });
const page = await browser.newPage();
await page.setViewport({ width: 1280, height: 860 });
const problems = [];
page.on("pageerror", (e) => problems.push(`page error: ${e.message}`));

const waitForText = (text) =>
  page.waitForFunction((t) => document.body.innerText.includes(t), { timeout: 15000 }, text);

async function check(name) {
  if (!(await page.evaluate(() => "axe" in window))) await page.addScriptTag({ content: axeSource });
  for (const scheme of ["light", "dark"]) {
    await page.emulateMediaFeatures([{ name: "prefers-color-scheme", value: scheme }]);
    const violations = await page.evaluate(async () =>
      (await window.axe.run(document, { runOnly: { type: "tag", values: ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"] } }))
        .violations.map((v) => `${v.id} (${v.nodes[0].target.join(" ")})`));
    if (violations.length) problems.push(`${name} [${scheme}]: ${violations.join("; ")}`);
  }
  await page.emulateMediaFeatures([{ name: "prefers-color-scheme", value: "light" }]);
  if (SHOTS) await page.screenshot({ path: `${SHOTS}/${name}.png`, fullPage: true });
  console.log(`ok  ${name}`);
}

async function field(labelText) {
  const handle = await page.evaluateHandle((text) => {
    const label = [...document.querySelectorAll("label")].find((l) => l.textContent.trim().startsWith(text));
    return label?.querySelector("select, input, textarea") ?? (label?.htmlFor ? document.getElementById(label.htmlFor) : null);
  }, labelText);
  const el = handle.asElement();
  if (!el) throw new Error(`No field labelled "${labelText}"`);
  return el;
}

async function click(text, selector = "button, a") {
  const handle = await page.evaluateHandle((t, s) =>
    [...document.querySelectorAll(s)].find((el) => el.textContent.trim().startsWith(t)), text, selector);
  const el = handle.asElement();
  if (!el) throw new Error(`Nothing to click labelled "${text}"`);
  await el.click();
}

async function signInAs(displayName) {
  await page.goto(BASE, { waitUntil: "networkidle0" });
  await page.evaluate(() => sessionStorage.clear());
  await page.goto(BASE, { waitUntil: "networkidle0" });
  await waitForText("Sign in as");
  await (await field("Demo password")).type(PASSWORD);
  await click(displayName);
  await waitForText("Sign out");
}

async function openCase(id) {
  await page.goto(`${BASE}/#/cases/${id}`, { waitUntil: "networkidle0" });
  await waitForText("History");
}

try {
  await page.goto(BASE, { waitUntil: "networkidle0" });
  await page.evaluate(() => sessionStorage.clear());
  await page.reload({ waitUntil: "networkidle0" });
  await waitForText("Sign in as");
  await check("01-sign-in");

  // Resident submits a request; it is routed to Public Works.
  await signInAs("Alex Morgan");
  await waitForText("Your requests");
  await check("02-resident-requests");
  await click("New request", "a");
  await waitForText("New service request");
  await (await field("Category")).select("Pothole");
  await waitForText("Goes to Public Works");
  await (await field("Title")).type("Pothole at the end of Spruce Lane");
  await (await field("Description")).type("Deep pothole that fills with water; cars swerve to avoid it.");
  await (await field("Location")).type("Spruce Lane");
  await check("03-new-request");
  await click("Submit request");
  await waitForText("Pothole at the end of Spruce Lane");
  const id = Number((await page.evaluate(() => location.hash)).split("/").pop());
  await check("04-resident-case");

  // Supervisor assigns it to the Public Works agent.
  await signInAs("Jordan Taylor");
  await check("05-supervisor-cases");
  await openCase(id);
  await (await field("Assign to")).select("agent.priya");
  await click("Assign");
  await waitForText("Assigned to agent.priya");
  await check("06-supervisor-assigned");

  // The agent works and resolves it.
  await signInAs("Priya Nair");
  await openCase(id);
  await click("Start work");
  await waitForText("Triaged → In progress");
  await (await field("Note")).type("Filled and compacted; will recheck after the next rain.");
  await click("Mark resolved");
  await waitForText("In progress → Resolved");
  await check("07-agent-resolved");

  // The supervisor closes it and reviews the report.
  await signInAs("Jordan Taylor");
  await openCase(id);
  await click("Close case");
  await waitForText("Resolved → Closed");
  const steps = await page.$$eval(".timeline li", (items) => items.length);
  if (steps !== 6) problems.push(`expected 6 history entries, found ${steps}`);
  await check("08-closed-case");
  await page.goto(`${BASE}/#/report`, { waitUntil: "networkidle0" });
  await waitForText("average hours to resolve");
  await check("09-report");

  await page.setViewport({ width: 390, height: 844, isMobile: true });
  await page.goto(`${BASE}/#/cases`, { waitUntil: "networkidle0" });
  await waitForText("All cases");
  if (await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth))
    problems.push("horizontal scrolling at 390 px");
  await check("10-mobile-cases");
} catch (e) {
  problems.push(`${e.message} (at ${await page.evaluate(() => location.hash)})`);
  if (SHOTS) await page.screenshot({ path: `${SHOTS}/failure.png`, fullPage: true });
} finally {
  await browser.close();
}

if (problems.length) {
  console.error(`FAILED:\n- ${problems.join("\n- ")}`);
  process.exit(1);
}
console.log("All end-to-end and accessibility checks passed.");
