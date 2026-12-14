from playwright.sync_api import sync_playwright,expect
from pathlib import Path
import os
out=Path(os.environ['SCREENSHOTS']) if 'SCREENSHOTS' in os.environ else None
if out: out.mkdir(parents=True,exist_ok=True)
base=os.environ.get('SITE','http://127.0.0.1:4173')
errors=[]
with sync_playwright() as pw:
    browser=pw.chromium.launch(channel='chrome',headless=True)
    page=browser.new_page(viewport=dict(width=390,height=844),reduced_motion='reduce')
    page.on('pageerror',lambda e: errors.append(str(e)))
    page.on('console',lambda m:errors.append(m.text[:180]) if m.type=='error' else None)
    page.on('request',lambda r: errors.append('network: '+r.url) if r.method!='GET' or '/api/' in r.url else None)
    page.set_default_timeout(5000)
    def go(path):
        page.goto(base+path,wait_until='load')
        page.evaluate('document.fonts.ready')
        page.wait_for_timeout(120)
    def click(text):
        page.get_by_text(text,exact=True).first.click()
    def shot(name):
        if out: page.screenshot(path=out/('public-'+name+'.jpg'),full_page=True,quality=84)
    def layout(width,height):
        page.set_viewport_size(dict(width=width,height=height))
        page.evaluate('document.fonts.ready')
        page.wait_for_timeout(50)
        if page.evaluate('document.documentElement.scrollWidth')>width: errors.append('overflow '+page.url+' '+str(width))
    def check_home_photos():
        sizes=[(390,844),(768,1024),(1440,810),(1920,1080),(1905,770)]
        for width,height in sizes:
            layout(width,height)
            page.locator('.reflections').evaluate("el => el.scrollIntoView({block:'center', behavior:'instant'})")
            gaps=page.evaluate("""async () => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))
                const rect = selector => document.querySelector(selector).getBoundingClientRect()
                const left = rect('.reflections img:first-child')
                const right = rect('.reflections img:last-child')
                return [
                    right.left - left.right,
                    rect('.banner').top - Math.max(left.bottom, right.bottom),
                    rect('.inspection > img').top - rect('.compare').bottom
                ]
            }""")
            assert min(gaps)>=7.9, (width,gaps)
        page.emulate_media(reduced_motion='no-preference')
        for width,height in sizes:
            layout(width,height)
            distance=page.evaluate("document.querySelector('#choice').offsetTop-document.querySelector('header').offsetHeight")
            for progress,visible in [(0,'.hero'),(.26,'.reflections img:first-child'),(.58,'.reflections img:last-child'),(1,'.banner'),(0,'.hero')]:
                page.evaluate("y=>window.scrollTo({top:y,behavior:'instant'})",progress*distance)
                page.evaluate("new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))")
                expect(page.locator(visible)).to_be_in_viewport()
                if progress in (0,1):
                    expect(page.locator('.reflections')).to_have_css('opacity','0')
                else:
                    expect(page.locator('.reflections')).to_have_css('opacity','1')
                    expect(page.locator(visible)).to_have_css('opacity','1')
        click('Выбрать услугу')
        expect(page.locator('#choice')).to_be_in_viewport()
        for label,title in [('Вернуть блеск','Блеск'),('Изменить вид','Стиль'),('Защитить кузов','Защита')]:
            click(label)
            active=page.locator('.banner [aria-hidden=false]')
            expect(active).to_have_text(title)
            expect(active).to_have_css('opacity','1')
        question=page.locator('.faq summary').nth(1)
        question.click()
        expect(page.locator('.faq details p').nth(1)).to_be_visible()
        question.click()
        expect(page.locator('.faq details p').nth(1)).to_be_hidden()
        page.emulate_media(reduced_motion='reduce')
    try:
        paths=['/','/services','/works','/studio','/contacts','/privacy','/consent','/request','/request/receipt','/unknown']+['/services/'+k for k in ['ppf','ceramic','polishing','interior','vinyl','chrome-delete']]+['/works/'+k for k in ['g-class','s-class','gle']]
        light_bg='rgb(255, 255, 255)'
        for path in paths:
            go(path)
            expect(page.locator('h1')).to_have_count(1)
            for section in page.locator('main .paper').all():
                expect(section).to_have_css('background-color',light_bg)
            if path in ['/services','/works','/contacts','/privacy','/consent','/request/receipt']:
                expect(page.locator('header')).to_have_css('background-color',light_bg)
            for w,h in [(320,640),(390,844),(768,1024),(1440,810)]:
                layout(w,h)
                if w==390 and path in ['/','/services/ppf','/works/g-class','/request','/contacts','/works']:shot((path[1:] or 'home').replace('/','-'))
                if w==1440 and path in ['/','/works','/studio','/services/ppf','/request']:shot('wide-'+(path[1:] or 'home').replace('/','-'))
        print('19 pages checked, 4 widths',errors,flush=True)
        go('/')
        check_home_photos()
        layout(390,844)
        go('/works')
        page.get_by_role('button',name='Открыть меню').click()
        page.get_by_role('button',name='Закрыть меню').click()
        go('/works?service=ppf')
        expect(page.locator('.work-list a')).to_have_count(1)
        go('/services?group=Защита')
        expect(page.locator('.catalog-body nav a')).to_have_count(2)
        for w,h in [(390,844),(1440,810)]:
            layout(w,h)
            go('/')
            click('Выбрать услугу')
            expect(page.locator('#choice')).to_be_in_viewport()
            click('Защитить кузов')
            page.locator('.matches a').first.click()
            click('Передняя часть')
            click('Узнать стоимость')
            select=page.locator('main select')
            expect(select.nth(0)).to_have_value('ppf')
            expect(select.nth(1)).to_have_value('front')
            select.nth(1).select_option('body')
            click('Убрать')
            expect(select.nth(1)).to_have_value('')
            select.nth(1).select_option('front')
            click('Проверить заявку')
            expect(page.locator('[role=alert]')).to_have_count(2)
            tel=page.locator('input[type=tel]')
            tel.fill('+7 900 000 00 00')
            click('Текст согласия')
            click('← Вернуться к форме')
            expect(tel).to_have_value('+7 900 000 00 00')
            expect(page.locator('input[type=checkbox]')).not_to_be_checked()
            page.locator('input[type=checkbox]').check()
            click('Проверить заявку')
            expect(page.locator('h1')).to_have_text('Проверьте заявку')
            expect(page.locator('dl')).to_contain_text('Передняя часть')
            click('Очистить черновик')
            expect(tel).to_have_value('')
            go('/services/ppf')
            click('Узнать стоимость')
            expect(select.nth(1)).to_have_value('')
            select.first.select_option('')
            expect(select).to_have_count(1)
            tel.fill('+7 900 000 00 00')
            page.locator('input[type=checkbox]').check()
            click('Проверить заявку')
            expect(page.locator('dl')).to_contain_text('Консультация')
            page.reload(wait_until='networkidle')
            expect(page.locator('h1')).to_have_text('Нет подтверждения')
            print('form',w,flush=True)
        go('/services/interior')
        click('Руль')
        click('Текстиль')
        click('Узнать стоимость')
        expect(page.locator('main input:checked')).to_have_count(2)
        page.locator('main select').first.select_option('ppf')
        expect(page.locator('main select').nth(1)).to_have_value('')
        go('/services')
        for label,n in [('Защита',2),('Восстановление',1),('Стайлинг',2),('Салон',1),('Все',6)]:
            click(label)
            expect(page.locator('.catalog-body nav a')).to_have_count(n)
        go('/works')
        page.locator('.works > .work-filters select').first.select_option('gle')
        expect(page.locator('.work-list a')).to_have_count(1)
        page.locator('.work-list a').first.click()
        page.locator('.cover').click()
        page.keyboard.press('ArrowRight')
        expect(page.locator('.gallery')).to_contain_text('2 / 5')
        page.keyboard.press('Escape')
        expect(page.locator('.cover')).to_be_focused()
        click('← Все работы')
        expect(page.locator('.work-list a')).to_have_count(1)
        layout(390,844)
        click('Фильтры (1)')
        expect(page.locator('dialog[open]')).to_have_css('background-color',light_bg)
        page.locator('dialog[open] select').last.select_option('vinyl')
        click('Показать')
        expect(page.locator('.work-list a')).to_have_count(0)
        click('Сбросить фильтры')
        expect(page.locator('.work-list a')).to_have_count(3)
        go('/services/vinyl')
        click('Смотреть проект')
        click('Хочу похожий результат')
        page.locator('dialog[open] button').nth(1).click()
        expect(page.locator('main select').first).to_have_value('vinyl')
        print('works and services OK, errors',errors,flush=True)
        assert not errors
    finally:
        browser.close()
