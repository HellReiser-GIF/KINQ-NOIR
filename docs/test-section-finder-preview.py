"""Browser-only fixture: run npm run build under Preview/web first. Requires Playwright + Chromium."""
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from playwright.sync_api import sync_playwright, expect
import os
import shutil

class QuietHandler(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass

root = Path(__file__).resolve().parents[1] / 'Preview/web/dist'
assert (root / 'index.html').is_file(), 'Build the preview before testing'
server = ThreadingHTTPServer(('127.0.0.1', 0), partial(QuietHandler, directory=root))
Thread(target=server.serve_forever, daemon=True).start()
try:
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=os.environ.get('CHROMIUM_BIN') or shutil.which('chromium') or None)
        for width,height,scheme in [(1200,820,'dark'), (650,520,'dark'), (480,440,'light')]:
            page = browser.new_page(viewport={'width':width,'height':height}, color_scheme=scheme)
            errors = []
            page.on('pageerror', lambda e: errors.append(str(e)))
            page.route('**/*', lambda route: route.continue_() if route.request.url.startswith(f'http://127.0.0.1:{server.server_port}/') else route.abort())
            page.goto(f'http://127.0.0.1:{server.server_port}/')
            # Keep all existing active-sidebar assertions in the explicitly expanded mode.
            page.locator('nav').get_by_role('button',name='Настройки',exact=True).click()
            page.get_by_role('button',name='Расширенный',exact=True).click()
            page.locator('nav').get_by_role('button',name='Обзор',exact=True).click()
            button = page.get_by_role('button',name='Найти раздел',exact=True)
            expect(button).to_be_visible()
            button.focus()
            page.keyboard.press('Enter')
            modal = page.get_by_role('dialog',name='Быстрый переход')
            expect(modal).to_be_visible()
            field = modal.get_by_role('textbox',name='Найти раздел')
            expect(field).to_be_focused()
            expect(modal.get_by_role('status')).to_have_text('Найдено разделов: 11')
            field.fill('неизвестныйпараметр')
            expect(modal.get_by_role('status')).to_contain_text('Разделы не найдены')
            field.press('Enter')
            expect(modal).to_be_visible()
            field.fill('обновления')
            expect(modal.get_by_role('status')).to_have_text('Найдено разделов: 2')
            field.press('Enter')
            expect(modal).to_be_visible()
            field.fill('телеграм')
            expect(modal.get_by_role('status')).to_have_text('Найдено разделов: 1')
            field.press('Enter')
            expect(modal).to_have_count(0)
            expect(page.locator('nav [aria-current="page"]')).to_have_attribute('aria-label','Telegram')
            button.click()
            field.fill('диагностика')
            modal.get_by_role('button',name='Диагностика',exact=True).click()
            expect(modal).to_have_count(0)
            expect(page.locator('nav [aria-current="page"]')).to_have_attribute('aria-label','Диагностика')
            button.click()
            expect(modal).to_be_visible()
            page.keyboard.press('Escape')
            expect(modal).to_have_count(0)
            expect(button).to_be_focused()
            assert not errors, errors
            print(f'PASS {width}x{height}, {scheme}: keyboard entry, focus, 11 sections, no results, ambiguous Enter, single Enter, click, Escape and focus restoration')
            page.close()
        browser.close()
finally:
    server.shutdown()
    server.server_close()
