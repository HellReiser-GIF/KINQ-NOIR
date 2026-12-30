"""Use npm ci in Preview/web and verified Chromium / Playwright. Isolated simulated backend only."""
from functools import partial
from http.server import SimpleHTTPRequestHandler,ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from tempfile import TemporaryDirectory
import os,shutil,subprocess
from playwright.sync_api import sync_playwright,expect
web=Path(__file__).resolve().parents[1]/'Preview/web'
class QuietHandler(SimpleHTTPRequestHandler):
    def log_message(self,*_): pass
with TemporaryDirectory(dir=web) as temp:
    temp=Path(temp); fixture=temp/'action-history-fixture.tsx'
    shutil.copy(Path(__file__).with_name('action-history-fixture.tsx'),fixture)
    link=temp/'src';link.symlink_to(web/'src',target_is_directory=True)
    subprocess.run([str(web/'node_modules/.bin/esbuild'),str(fixture),'--bundle','--outdir='+str(temp),'--entry-names=fixture','--loader:.svg=dataurl','--loader:.png=dataurl','--loader:.jpg=dataurl'],check=True,cwd=web)
    (temp/'index.html').write_text('<html><head><link rel="stylesheet" href="fixture.css"></head><body><div id="root"></div><script src="fixture.js"></script></body></html>')
    server=ThreadingHTTPServer(('127.0.0.1',0),partial(QuietHandler,directory=temp))
    Thread(target=server.serve_forever,daemon=True).start()
    try:
        with sync_playwright() as pw:
            browser=pw.chromium.launch(executable_path=os.environ.get('CHROMIUM_BIN') or shutil.which('chromium') or None)
            for width,height,corrupt,updates_only in [(1200,820,False,False),(650,520,False,False),(480,440,False,False),(480,440,True,False),(480,440,False,True)]:
                page=browser.new_page(viewport={'width':width,'height':height})
                errs=[]; outside=[]; origin=f'http://127.0.0.1:{server.server_port}/'
                page.on('pageerror',lambda e:errs.append(str(e)))
                def route(r):
                    if r.request.url.startswith(origin):r.continue_()
                    else:outside.append(r.request.url);r.abort()
                page.route('**/*',route)
                page.goto(origin+('?corrupt=1' if corrupt else '?updatesOnly=1' if updates_only else ''))
                page.get_by_role('button',name='Журнал действий',exact=True).click()
                dialog=page.get_by_role('dialog',name='Журнал действий')
                expect(dialog).to_be_visible()
                assert page.evaluate('window.qaCalls')==['kinqActionHistoryGet']
                if corrupt:
                    expect(dialog.get_by_text('Не удалось прочитать локальный журнал действий.')).to_be_visible()
                    assert 'SECRET_FIXTURE' not in dialog.inner_text()
                elif updates_only:
                    dialog.get_by_role('button',name='Диагностика (0)').click()
                    expect(dialog.get_by_text('В этой категории пока нет записей.')).to_be_visible()
                    expect(dialog.get_by_text('Показано 0 из 2')).to_be_visible()
                    expect(dialog.get_by_role('button',name='Очистить историю')).to_be_enabled()
                    assert page.evaluate('window.qaCalls')==['kinqActionHistoryGet']
                else:
                    expect(dialog.locator('li')).to_have_count(4)
                    expect(dialog.locator('li').nth(0)).to_have_text('Проверка или загрузка не завершена: ошибка')
                    expect(dialog.get_by_text('Показано 4 из 4')).to_be_visible()
                    diagnostic=dialog.get_by_role('button',name='Диагностика (1)')
                    diagnostic.focus(); page.keyboard.press('Enter')
                    expect(diagnostic).to_have_attribute('aria-pressed','true')
                    expect(dialog.locator('li')).to_have_count(1)
                    expect(dialog.get_by_text('Показано 1 из 4')).to_be_visible()
                    expect(dialog.locator('li').first).to_have_text('Диагностика завершена; это не подтверждение работы сервиса')
                    dialog.get_by_role('button',name='Обновления (3)').click()
                    expect(dialog.locator('li')).to_have_count(3)
                    dialog.get_by_role('button',name='Все (4)').click()
                    expect(dialog.locator('li')).to_have_count(4)
                    assert page.evaluate('window.qaCalls')==['kinqActionHistoryGet']

                dialog.get_by_role('button',name='Очистить историю').click()
                confirm=page.get_by_role('dialog',name='Очистить журнал действий?')
                expect(confirm).to_be_visible()
                confirm.get_by_role('button',name='Отмена').click()
                assert page.evaluate('window.qaCalls')==['kinqActionHistoryGet']
                page.get_by_role('button',name='Журнал действий',exact=True).click()
                dialog.get_by_role('button',name='Очистить историю').click()
                confirm.get_by_role('button',name='Очистить',exact=True).click()
                expect(confirm).to_have_count(0)
                assert page.evaluate('window.qaCalls')==['kinqActionHistoryGet','kinqActionHistoryGet','kinqActionHistoryClear']
                expect(page.get_by_role('button',name='Журнал действий',exact=True)).to_be_enabled()
                page.get_by_role('button',name='Журнал действий',exact=True).click()
                expect(dialog.get_by_text('История пока пуста.')).to_be_visible()
                expect(dialog.get_by_role('button',name='Очистить историю')).to_be_disabled()
                assert not errs and not outside,(errs,outside)
                print(f'PASS {width}x{height}, corrupt={corrupt}, updates_only={updates_only}: read, category filter, ordering, cancel, confirmed clear, empty state, no external calls')
                page.close()
            browser.close()
    finally:server.shutdown();server.server_close()
