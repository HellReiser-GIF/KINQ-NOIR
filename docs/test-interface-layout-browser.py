"""Local-only Chromium test of the actual desktop JS bundle with a synthetic WPF bridge.
Build both bundles first. No native WebView2 or real network/backend operations in this fixture.
"""
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from tempfile import TemporaryDirectory
import json, os, shutil, subprocess
from playwright.sync_api import sync_playwright, expect

web = Path(__file__).resolve().parents[1] / 'Preview/web'
key = 'kinq-noir.interface-layout.v1'
required = ['overview','profiles','components','settings','more']
optional = ['split','memory','game','health','telegram','network','diagnostics']
cards = ['shortcuts','technicalMetrics','services','recentActivity','logButton']
class QuietHandler(SimpleHTTPRequestHandler):
    def log_message(self, *_): pass
assert (web/'dist-desktop/index.html').is_file(), 'Build desktop bundle first'
with TemporaryDirectory(dir=web) as tmp:
    tmp=Path(tmp)
    js=tmp/'demo.mjs'
    subprocess.run([str(web/'node_modules/.bin/esbuild'),str(web/'src/demo.ts'),'--bundle','--platform=node','--format=esm',f'--outfile={js}'],check=True,cwd=web)
    fixtures=json.loads(subprocess.check_output(['node','--input-type=module','-e',f"import {{makeScenario}} from {json.dumps(js.as_uri())}; console.log(JSON.stringify(Object.fromEntries(['running','error','update'].map(s=>[s,makeScenario(s)]))))"],text=True))
    for state in fixtures.values(): state['components']['manager']['installed']='1.4.0'; state['components']['manager']['available']='1.4.0'
    server=ThreadingHTTPServer(('127.0.0.1',0),partial(QuietHandler,directory=web/'dist-desktop'))
    Thread(target=server.serve_forever,daemon=True).start()
    origin=f'http://127.0.0.1:{server.server_port}/'
    init='''
    (()=>{
      const fixtures=DATA;
      const bridge=new EventTarget();
      window.qaMessages=[];
      const send=(state)=>bridge.dispatchEvent(new MessageEvent('message',{data:{type:'snapshot',state:structuredClone(state)}}));
      window.qaScenario=(name)=>send(fixtures[name]);
      bridge.postMessage=(message)=>{
        window.qaMessages.push(message.type==='request'?{type:message.type,operation:message.request.operation}:{type:message.type});
        if(message.type==='connect')queueMicrotask(()=>send(fixtures.running));
        if(message.type==='request')queueMicrotask(()=>bridge.dispatchEvent(new MessageEvent('message',{data:{type:'response',id:message.id,ok:false,error:'Synthetic fixture: requests not executed'}})));
      };
      window.chrome={...(window.chrome||{}),webview:bridge};
    })();
    '''.replace('DATA',json.dumps(fixtures,ensure_ascii=False))
    try:
        with sync_playwright() as pw:
            browser=pw.chromium.launch(executable_path=os.environ.get('CHROMIUM_BIN') or shutil.which('chromium') or None)
            for w,h,scheme in [(1200,820,'dark'),(650,520,'dark'),(480,440,'light')]:
                ctx=browser.new_context(viewport={'width':w,'height':h},color_scheme=scheme)
                ctx.add_init_script(init)
                page=ctx.new_page();errors=[];outside=[]
                page.on('pageerror',lambda e:errors.append(str(e)))
                def route(r):
                    if r.request.url.startswith(origin):r.continue_()
                    else:outside.append(r.request.url);r.abort()
                page.route('**/*',route);page.goto(origin)
                shell=page.locator('.app-shell');expect(shell).to_have_attribute('data-layout-mode','simple')
                nav=page.locator('nav[aria-label="Основная навигация"]')
                def ids():return nav.locator('[data-layout-nav]').evaluate_all('(nodes)=>nodes.map(n=>n.dataset.layoutNav)')
                assert set(ids())==set(required),ids()
                expect(page.locator('.overview-primary')).to_be_visible()
                expect(page.get_by_role('button',name='Остановить',exact=True)).to_be_visible()
                expect(page.get_by_role('button',name='Обновление KINQ NOIR')).to_be_visible()
                expect(page.locator('[data-layout-card]')).to_have_count(0)
                screenshot_dir=os.environ.get('QA_LAYOUT_SCREENSHOT_DIR')
                if screenshot_dir:
                    Path(screenshot_dir).mkdir(parents=True,exist_ok=True)
                    page.screenshot(path=str(Path(screenshot_dir)/f'simple-{w}x{h}.png'))
                more=nav.get_by_role('button',name='Ещё',exact=True);more.focus();page.keyboard.press('Enter')
                dialog=page.get_by_role('dialog',name='Все разделы');expect(dialog).to_be_visible()
                expect(dialog.locator('.navigation-search-results button')).to_have_count(11)
                field=dialog.get_by_role('textbox',name='Найти раздел');expect(field).to_be_focused()
                field.fill('диагностика');dialog.get_by_role('button',name='Диагностика',exact=True).click()
                expect(dialog).to_have_count(0);expect(page.locator('main h1')).to_have_text('Диагностика')
                expect(more).to_have_attribute('aria-current','page')
                expect(page.locator('main h1')).to_be_focused()
                # Hidden page also discoverable via original section finder.
                button=page.get_by_role('button',name='Найти раздел',exact=True);button.click()
                search=page.get_by_role('dialog',name='Быстрый переход');expect(search.locator('.navigation-search-results button')).to_have_count(11)
                search.get_by_role('textbox').fill('телеграм');search.get_by_role('textbox').press('Enter')
                expect(search).to_have_count(0);expect(page.locator('.kinq-topbar strong')).to_have_text('Telegram')
                expect(more).to_have_attribute('aria-current','page')
                nav.get_by_role('button',name='Настройки',exact=True).click()
                expect(page.get_by_role('button',name='Проверить обновления',exact=True)).to_be_visible()
                expect(page.locator('.kinq-update-card h2')).to_have_text('KINQ NOIR · 1.4.0')
                expect(page.locator('.kinq-candidate-changelog summary')).to_have_text('Изменения версии 1.4.0')
                expect(page.locator('details.settings-section:not([open])')).to_have_count(2)
                page.get_by_role('button',name='Свой',exact=True).click()
                expect(shell).to_have_attribute('data-layout-mode','custom')
                page.get_by_role('switch',name='Раздел: Smart Split',exact=True).click()
                page.get_by_role('switch',name='Карточка: Недавние события',exact=True).click()
                if screenshot_dir:
                    page.locator('#interface-layout-settings').scroll_into_view_if_needed()
                    page.screenshot(path=str(Path(screenshot_dir)/f'custom-{w}x{h}.png'))
                expect(nav.locator('[data-layout-nav="split"]')).to_be_visible()
                assert set(ids())==set(required+['split']),ids()
                page.evaluate("localStorage.setItem('test-unrelated','keep')")
                before=page.evaluate(f'JSON.parse(localStorage.getItem({json.dumps(key)}))')
                assert before=={'schema':1,'mode':'custom','pages':['split'],'cards':['recentActivity']},before
                nav.get_by_role('button',name='Обзор',exact=True).click()
                expect(page.locator('[data-layout-card="recentActivity"]')).to_be_visible()
                expect(page.locator('[data-layout-card]')).to_have_count(1)
                # Simulate critical state in actual desktop UI. Focus on the temporary
                # diagnostics navigation must recover if that control disappears.
                page.evaluate("qaScenario('error')")
                critical=nav.get_by_role('button',name='Диагностика',exact=True);expect(critical).to_be_visible()
                expect(page.get_by_role('button',name='Открыть диагностику')).to_be_visible()
                expect(page.get_by_role('button',name='Контроль и откат')).to_be_visible()
                critical.focus();page.evaluate("qaScenario('running')")
                expect(critical).to_have_count(0);expect(more).to_be_focused()
                assert page.evaluate(f'JSON.parse(localStorage.getItem({json.dumps(key)}))')==before
                assert not [m for m in page.evaluate('qaMessages') if m['type']=='request']
                # A browser reload recreates the desktop JS app, not the native process.
                page.reload();expect(shell).to_have_attribute('data-layout-mode','custom')
                assert set(ids())==set(required+['split'])
                expect(page.locator('[data-layout-card="recentActivity"]')).to_be_visible()
                nav.get_by_role('button',name='Настройки',exact=True).click()
                page.get_by_role('button',name='Расширенный',exact=True).click()
                expect(shell).to_have_attribute('data-layout-mode','advanced')
                assert set(ids())==set(required+optional)
                nav.get_by_role('button',name='Обзор',exact=True).click()
                expect(page.locator('[data-layout-card]')).to_have_count(len(cards))
                nav.get_by_role('button',name='Настройки',exact=True).click()
                page.get_by_role('button',name='Свой',exact=True).click()
                expect(page.get_by_role('switch',name='Раздел: Smart Split')).to_have_attribute('aria-checked','true')
                page.get_by_role('button',name='Сбросить интерфейс').click()
                expect(shell).to_have_attribute('data-layout-mode','simple')
                assert set(ids())==set(required)
                assert page.evaluate(f'JSON.parse(localStorage.getItem({json.dumps(key)}))')=={'schema':1,'mode':'simple','pages':[],'cards':[]}
                assert page.evaluate("localStorage.getItem('test-unrelated')")=='keep'
                assert not [m for m in page.evaluate('qaMessages') if m['type']=='request']
                # Corrupt persisted preferences fail closed to a simple interface.
                page.evaluate(f'localStorage.setItem({json.dumps(key)},"{{")');page.reload()
                expect(shell).to_have_attribute('data-layout-mode','simple')
                assert set(ids())==set(required)
                # Simulated storage quota/policy failure must not report persistent success.
                page.evaluate(f'''(() => {{const original=Storage.prototype.setItem;Storage.prototype.setItem=function(k,v){{if(k==={json.dumps(key)})throw new Error('test denied');return original.call(this,k,v)}};window.qaRestoreStore=()=>{{Storage.prototype.setItem=original}}}})()''')
                nav.get_by_role('button',name='Настройки',exact=True).click()
                page.get_by_role('button',name='Расширенный',exact=True).click()
                expect(shell).to_have_attribute('data-layout-mode','advanced')
                expect(page.get_by_text('Не удалось сохранить вид интерфейса')).to_be_visible()
                assert page.evaluate(f'localStorage.getItem({json.dumps(key)})')=='{'
                page.evaluate('qaRestoreStore()');page.get_by_role('button',name='Сбросить интерфейс').click()
                expect(shell).to_have_attribute('data-layout-mode','simple')
                expect(page.get_by_text('Не удалось сохранить вид интерфейса')).to_have_count(0)
                assert not [m for m in page.evaluate('qaMessages') if m['type']=='request']
                assert not outside and not errors,(outside,errors)
                print(f'PASS {w}x{h} {scheme}: desktop bundle simple/More/search/custom/reload/critical focus/advanced/reset/corrupt/storage denied, no native requests or external traffic')
                ctx.close()
            browser.close()
    finally:server.shutdown();server.server_close()
