"""Local demo-only UI QA. Run npm run build in Preview/web, then this with Playwright/Chromium."""
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from playwright.sync_api import sync_playwright, expect
import os
import shutil

class QuietHandler(SimpleHTTPRequestHandler):
    def log_message(self, *_): pass

root = Path(__file__).resolve().parents[1] / 'Preview/web/dist'
assert (root / 'index.html').is_file(), 'Build the preview before testing'
server = ThreadingHTTPServer(('127.0.0.1', 0), partial(QuietHandler, directory=root))
Thread(target=server.serve_forever, daemon=True).start()
try:
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=os.environ.get('CHROMIUM_BIN') or shutil.which('chromium') or None)
        for width,height,scheme in [(1200,820,'dark'), (650,520,'dark'), (480,440,'light')]:
            page = browser.new_page(viewport={'width':width,'height':height}, color_scheme=scheme)
            errors=[]; external=[]
            page.on('pageerror', lambda e: errors.append(str(e)))
            origin=f'http://127.0.0.1:{server.server_port}/'
            def route(r):
                if r.request.url.startswith(origin): r.continue_()
                else: external.append(r.request.url); r.abort()
            page.route('**/*',route)
            page.goto(origin)
            page.locator('nav [aria-label="Стратегии"]').click()
            expect(page.get_by_role('heading',name='Каталог стратегий')).to_be_visible()
            field=page.get_by_role('searchbox',name='Найти профиль')
            reset=page.get_by_role('button',name='Сбросить поиск',exact=True)
            rows=page.locator('.config-table tbody tr')
            selected=page.locator('.config-table tbody tr[data-selected="true"]')
            expect(reset).to_be_disabled()
            expect(rows).to_have_count(15)
            expect(selected).to_have_count(1)
            rows.nth(1).get_by_role('checkbox').click()
            expect(selected).to_have_count(2)
            names=selected.locator('th').all_text_contents()
            active=page.locator('.active-tag').locator('..').get_attribute('title')
            # The search filter must not affect the truth of hidden selections.
            field.fill('unmatched fixture')
            expect(rows).to_have_count(0)
            expect(page.get_by_text('Конфиги не найдены',exact=True)).to_be_visible()
            expect(reset).to_be_enabled()
            reset.focus()
            page.keyboard.press('Enter')
            expect(field).to_have_value('')
            expect(field).to_be_focused()
            expect(reset).to_be_disabled()
            expect(rows).to_have_count(15)
            expect(selected).to_have_count(2)
            assert selected.locator('th').all_text_contents() == names
            assert page.locator('.active-tag').locator('..').get_attribute('title') == active
            field.fill('ALT 2')
            expect(rows).to_have_count(3)
            reset.click()
            expect(rows).to_have_count(15)
            expect(selected).to_have_count(2)
            assert selected.locator('th').all_text_contents() == names
            assert not errors, errors
            assert not external, external
            print(f'PASS {width}x{height} {scheme}: empty result, keyboard and pointer clear, restored rows, unchanged selected rows and active profile, focus, no external calls')
            page.close()
        browser.close()
finally:
    server.shutdown()
    server.server_close()
