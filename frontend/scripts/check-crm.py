"""Visual regression check for the interactive CRM examples.

Run against a local build with Chrome, playwright, pymupdf and pillow.
No credentials are required. No test requests are written to the API.
"""
import argparse
import io
from pathlib import Path

import pymupdf
from PIL import Image, ImageChops, ImageStat
from playwright.sync_api import sync_playwright

parser = argparse.ArgumentParser()
parser.add_argument("--site", default="http://127.0.0.1:4173")
parser.add_argument("--pdf", type=Path, default=Path("../design/Infinity-CRM.pdf"))
parser.add_argument("--screenshots", type=Path)
args = parser.parse_args()
if args.screenshots:
    args.screenshots.mkdir(parents=True, exist_ok=True)

with sync_playwright() as pw, pymupdf.open(args.pdf) as pdf:
    browser = pw.chromium.launch(channel="chrome", headless=True)
    page = browser.new_page(viewport={"width": 1440, "height": 910})
    page.set_default_timeout(12000)
    errors = []
    page.on("pageerror", lambda exc: errors.append(str(exc)))
    page.on("request", lambda req: errors.append(req.url) if "/api/" in req.url else None)
    root = args.site.rstrip("/") + "/crm/demo/"
    page.goto(root + "1", wait_until="networkidle")
    page.get_by_role("button", name="Войти", exact=True).wait_for()
    # Compare at the PDF's native scale, independent of the compact desktop default.
    page.keyboard.press("m")
    page.locator(".crm-scale input").check()
    page.keyboard.press("Escape")
    scores = []
    for number, sheet in enumerate(pdf, 1):
        if number > 1:
            page.keyboard.press("m")
            page.locator(".crm-picker select").select_option(str(number))
            page.wait_for_url(root + str(number))
            page.locator(".crm-picker").wait_for(state="detached")
        page.evaluate("document.fonts.ready")
        page.evaluate("Promise.all(Array.from(document.images, img => img.decode()))")
        page.evaluate("new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")
        frame = Image.open(io.BytesIO(page.screenshot())).convert("RGB")
        reference = Image.open(io.BytesIO(sheet.get_pixmap().tobytes())).convert("RGB")
        diff = ImageChops.difference(frame, reference)
        score = sum(ImageStat.Stat(diff).mean) / 3
        scores.append(score)
        if args.screenshots:
            frame.save(args.screenshots / f"crm-{number:03}.png")
        if score > 5:
            errors.append(f"Screen {number}, mean absolute error {score:.2f}")
    page.set_viewport_size({"width": 390, "height": 844})
    page.goto(root + "8", wait_until="networkidle")
    page.get_by_role("link", name="Взять в работу").first.click()
    page.wait_for_url(root + "10")
    assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
    browser.close()
    print(f"{len(scores)} screens, RGB MAE {sum(scores)/len(scores):.3f}, maximum {max(scores):.3f}")
    assert len(scores) == 105 and not errors, errors

