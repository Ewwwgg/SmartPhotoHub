"""End-to-end tests for a local site seeded with the five bundled images.
Run against a dedicated test database and a real, ready local model.
"""
import io
import os
import re
import tempfile
from pathlib import Path

from PIL import Image
from playwright.sync_api import expect, sync_playwright

root = Path(__file__).resolve().parents[1]
proof = root / "Screenshots"
base = os.environ.get("SMARTPHOTO_TEST_URL", "http://127.0.0.1:5085").rstrip("/")
seed = root / "demo/photos/coffee.jpg"


def snap(page, name):
    proof.mkdir(exist_ok=True)
    captured = page.screenshot(full_page=True, animations="disabled")
    Image.open(io.BytesIO(captured)).save(proof / (name + ".webp"), format="WEBP", quality=82, method=6)


def file(name, content, mime="image/jpeg"):
    return {"name": name, "mimeType": mime, "buffer": content}


def main():
    with sync_playwright() as p:
        browser = p.chromium.launch(executable_path=os.getenv("CHROME_BIN") or None, args=["--disable-dev-shm-usage"])
        page = browser.new_page(viewport={"width": 1160, "height": 800})
        assert page.request.get(base + "/health/ready").json() == {"database": "SQL Server"}
        assert page.goto(base).ok
        cards = page.get_by_test_id("photo-card")
        expect(cards).to_have_count(5)
        expect(page.get_by_test_id("provider")).to_have_attribute("data-provider", "Local")
        assert page.locator("html").get_attribute("lang") == "uk"
        for img in cards.locator("img").all():
            img.scroll_into_view_if_needed()
            expect(img).to_be_visible()
            assert img.evaluate("e => e.decode().then(() => e.naturalWidth > 0)")
        page.evaluate("scrollTo(0, 0)")
        snap(page, "01-gallery")
        page.set_viewport_size({"width": 390, "height": 844})
        assert page.evaluate("document.documentElement.scrollWidth === innerWidth")
        assert page.get_by_test_id("upload-link").is_visible()
        # A representative first viewport keeps the mobile evidence readable.
        mobile = page.screenshot(animations="disabled")
        Image.open(io.BytesIO(mobile)).save(proof / "06-mobile.webp", format="WEBP", quality=84)
        page.set_viewport_size({"width": 1160, "height": 800})
        print("PASS SQL health, seeded gallery 5/5, five real images, mobile layout")

        expect(page.get_by_test_id("upload-link")).to_be_visible()
        page.get_by_test_id("upload-link").click()
        expect(page.get_by_test_id("upload-form")).to_be_visible()
        assert page.request.post(base+"/photos/upload", multipart={"file":file("no-csrf.jpg", seed.read_bytes())}).status == 400
        for item in [
            file("corrupt.jpg", b"not an image"),
            file("wrong.png", seed.read_bytes(), "image/png"),
            file("not-allowed.svg", b"<svg/>", "image/svg+xml"),
        ]:
            page.get_by_test_id("upload-file").set_input_files(item)
            with page.expect_navigation() as navigation:
                page.get_by_test_id("upload-submit").click()
            assert navigation.value.status == 400, item["name"]
            expect(page.get_by_test_id("upload-error")).to_be_visible()
        with tempfile.TemporaryDirectory(prefix="smartphoto-e2e-") as temp:
            big = Path(temp) / "oversize.jpg"
            with big.open("wb") as handle:
                handle.truncate(8 * 1024 * 1024 + 1)
            page.get_by_test_id("upload-file").set_input_files(big)
            with page.expect_navigation() as navigation:
                page.get_by_test_id("upload-submit").click()
            assert navigation.value.status == 400
            expect(page.get_by_test_id("upload-error")).to_be_visible()
        print("PASS rejects corrupt, mismatched, oversized, forbidden formats and POST without CSRF")

        page.goto(base + "/photos/upload")
        page.get_by_test_id("upload-file").set_input_files(file("test-upload.jpg", seed.read_bytes()))
        snap(page, "02-upload")
        with page.expect_navigation() as navigation:
            page.get_by_test_id("upload-submit").click()
        assert navigation.value.ok
        link = page.url
        match = re.search(r"/photos/(\d+)$", link)
        assert match, link
        ident = int(match.group(1))
        expect(page.get_by_test_id("photo-provider")).to_have_text("Локальна модель")
        expect(page.get_by_test_id("description")).to_contain_text(re.compile("coffee",re.I))
        tags = page.get_by_test_id("detail-tag")
        assert tags.count() >= 1 and "%" in tags.first.inner_text()
        assert page.request.get(link+"/image").headers["content-type"] == "image/jpeg"
        snap(page, "03-analysis")
        page.reload()
        expect(page.get_by_test_id("description")).to_contain_text(re.compile("coffee",re.I))
        print("PASS real inference, description, confidence tags, persisted and served JPEG")

        page.goto(base)
        q = page.get_by_test_id("search-input")
        q.fill("coffee")
        page.get_by_test_id("search-submit").click()
        expect(cards).to_have_count(2)
        snap(page, "04-search")
        # A tag-only text query matches even when it is absent from the caption.
        q.fill("dining table")
        page.get_by_test_id("search-submit").click()
        assert "test-upload.jpg" in cards.all_inner_texts()[0]
        page.goto(link)
        tags.filter(has_text=re.compile(r"^cup\s",re.I)).first.click()
        assert "tag=cup" in page.url
        expect(cards).to_have_count(2)
        snap(page, "05-tag-filter")
        print("PASS description search, LINQ tag search and clickable exact tag filter")

        page.goto(link)
        assert page.request.post(link+"/delete").status == 400
        page.get_by_test_id("delete-confirm").click()
        page.get_by_test_id("delete-photo").click()
        expect(cards).to_have_count(5)
        assert page.request.get(link).status == 404
        assert page.request.get(link+"/image").status == 404
        page.goto(base + "/?q=zzzz-no-results")
        expect(page.get_by_test_id("empty-gallery")).to_be_visible()
        print(f"PASS delete and 404 after delete; database cascade target PhotoId={ident}")
        browser.close()


if __name__ == "__main__":
    main()
