// Run node tools/editor/test_browser.cjs with Node 20+, Playwright Chromium,
// python3 and free loopback port 8891. No running editor required.
// EDITOR_QA_DIR optionally retains screenshots and the exported change file.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const {join} = require('node:path');
const {tmpdir} = require('node:os');
const {spawn} = require('node:child_process');
const {once} = require('node:events');
const {createHash} = require('node:crypto');
const {chromium} = require('playwright');

const scene = 'dialogue/personas/scenes/0360-juliana-one-dance.json';
const source = join(__dirname, '../../content');
const json = file => JSON.parse(fs.readFileSync(file, 'utf8'));
const original = json(join(source, scene));
const edited = 'One last <em>dance</em> before dawn?';
const narration = 'The door opens quietly.';
const title = 'A turn by the window';
const sha = path => createHash('sha256').update(fs.readFileSync(path)).digest('hex');
function hashes(dir) {
  return Object.fromEntries(fs.readdirSync(dir, {recursive:true}).filter(p => p.endsWith('.json'))
    .map(p => [p.replaceAll('\\','/'), sha(join(dir, p))]));
}

// Only the static export is inside the static server's root. Both servers run
// against the same copied sources, including the validation on Save to checkout.
const serve = `
import editor, sys, threading
from functools import partial
from pathlib import Path
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
root = Path(sys.argv[1])
editor.CONTENT = root / 'content'
editor.export(root / 'public' / 'nested')
class Quiet(SimpleHTTPRequestHandler):
    def log_message(self, *args): pass
editor.Handler.log_message = Quiet.log_message
with editor.EditorServer(8891) as local, ThreadingHTTPServer(
    ('127.0.0.1', 0), partial(Quiet, directory=root / 'public')) as static:
    for s in (local, static):
        threading.Thread(target=s.serve_forever, daemon=True).start()
    print(static.server_port, flush=True)
    sys.stdin.read()
    for s in (local, static): s.shutdown()
`;

async function shot(page, name) {
  if (process.env.EDITOR_QA_DIR)
    await page.screenshot({path:join(process.env.EDITOR_QA_DIR, name+'.png')});
}
const field = (page, name) => page.getByLabel(name, {exact:true});
const button = (parent, name) => parent.getByRole('button', {name, exact:typeof name === 'string'});
async function count(page, n) {
  await page.waitForFunction(n => document.querySelector('#count').textContent.trim() === String(n), n);
}
async function welcome(page) {
  await field(page, 'Opening line 1').waitFor();
  assert.match(await page.locator('#title').innerText(), /one dance/i);
  assert.match(await page.locator('#file').textContent(), /0360-juliana-one-dance.json/);
}
async function layout(page, ids) {
  await page.evaluate(() => document.fonts.ready);
  for (const id of ids) {
    const accessible = await page.locator('#'+id).evaluate(el => {
      const r = el.getBoundingClientRect();
      return r.width > 0 && r.height > 0 && r.left >= 0 && r.right <= innerWidth+1 &&
        el.contains(document.elementFromPoint(r.x+r.width/2, r.y+r.height/2));
    });
    assert.ok(accessible, 'Offscreen or covered control: '+id);
  }
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth+1));
}

async function edit(page) {
  await welcome(page);
  await count(page, 0);
  await layout(page, ['new','review','import','form','json','category','search']);
  const preview = page.locator('#preview');
  const first = field(page, 'Opening line 1');
  assert.equal(await first.inputValue(), original.lines[0].text);
  await preview.getByText(original.lines[0].text).waitFor();
  await shot(page, 'desktop');
  await first.fill(edited);
  await count(page, 1);
  await preview.getByText(edited).waitFor();
  assert.equal(await preview.locator('em').filter({hasText:'dance'}).count(), 0);
  await page.click('#undo');
  await count(page, 0);
  assert.equal(await first.inputValue(), original.lines[0].text);
  await page.click('#redo');
  assert.equal(await first.inputValue(), edited);
  for (const choice of original.choices) {
    await preview.getByText(choice.text, {exact:true}).click();
    await preview.getByText(choice.lines.at(-1).text).waitFor();
    await button(preview, 'Change reply').click();
  }
  await preview.getByText(original.choices[1].text, {exact:true}).click();
  await field(page, 'Reply 2 line 1').fill('Catch the next beat!');
  await preview.getByText('Catch the next beat!').waitFor();
  await field(page,'Opening add narration').click();
  await field(page,'Opening line 4').fill(narration);
  await field(page,'Move Opening line 4 up').click();
  assert.equal(await field(page,'Opening line 3').inputValue(), narration);
  await preview.getByText(narration).waitFor();
  await page.reload();
  await welcome(page);
  assert.equal(await first.inputValue(), edited);
  assert.equal(await field(page,'Opening line 3').inputValue(), narration);
  await page.click('#json');
  const raw = field(page, 'Source JSON');
  const valid = await raw.inputValue();
  for (const bad of ['{"id":', '{"id":"one","id":"two"}']) {
    await raw.fill(bad);
    assert.ok(await page.isDisabled('#review'));
    assert.ok(await page.isDisabled('#form'));
    await button(page, 'Restore last valid JSON').click();
    assert.equal(await raw.inputValue(),valid);
  }
  await page.click('#form');
  await page.fill('#search','wiesen-1-door');
  await page.locator('#list').getByText(/^Field lane$/i).first().click();
  await preview.getByText(/Green grass grows/).first().waitFor();
  await preview.locator('button[title$="wiesen-ana.json"]').click();
  assert.match(await page.locator('#file').textContent(), /triggers.*wiesen-ana.json/);
  await count(page,1);
  console.log('PASS malformed and duplicate JSON blocked, recovery and room to encounter link');
  await page.fill('#search', 'katryne-dawn-patrol');
  await page.locator('#list').getByText(/dawn patrol/i).first().click();
  await page.locator('#file').getByText(/katryne-dawn-patrol/).waitFor();
  await page.fill('#search', 'juliana-one-dance');
  await page.locator('#list').getByText(/one dance/i).first().click();
  await welcome(page);
  assert.equal(await first.inputValue(), edited);
  console.log('PASS desktop, live text, history, branches, line insertion, reload and search');
}

async function review(page, file) {
  const first = field(page, 'Opening line 1');
  const dialog = page.locator('#modal');
  await first.fill('');
  await page.waitForSelector('#validation.invalid');
  await page.click('#review');
  await dialog.waitFor();
  assert.match(await dialog.innerText(), /needs text|invalid|errors?/i);
  assert.equal(await dialog.getByRole('button',{name:/export/i,disabled:false}).count(), 0);
  await page.keyboard.press('Escape');
  await first.fill(edited);
  await page.waitForSelector('#validation.valid');
  await page.click('#new');
  await dialog.getByLabel('Title').fill(title);
  await button(dialog,/create/i).click();
  await count(page, 2);
  await field(page, 'Opening line 1').fill('Can you spare a moment?');
  await field(page, 'Opening line 2').fill('A moment, yes.');
  await page.waitForSelector('#validation.valid');
  await page.click('#review');
  await dialog.waitFor();
  await dialog.getByText(edited, {exact:false}).first().waitFor();
  assert.equal(await button(dialog, /save to checkout/i).count(), 0);
  await shot(page,'review');
  const download = page.waitForEvent('download');
  await button(dialog,/export/i).click();
  await (await download).saveAs(file);
  const patch = json(file);
  assert.equal(patch.version,1);
  assert.equal(patch.changes.length,2);
  const changed = patch.changes.find(r => r.path === scene);
  const created = patch.changes.find(r => r.path !== scene);
  assert.equal(changed.base,sha(join(source,scene)));
  const expected = structuredClone(original);
  expected.lines[0].text = edited;
  expected.lines.splice(2,0,{speaker:'narrator', text:narration});
  expected.choices[1].lines[0].text = 'Catch the next beat!';
  assert.deepEqual(changed.value,expected);
  assert.equal(created.base,null);
  assert.match(created.path,/^dialogue\/personas\/scenes\/\d{4}-[a-z0-9-]+\.json$/);
  assert.ok(created.path.endsWith('-'+created.value.id+'.json'));
  assert.equal(created.value.lines[1].text,'A moment, yes.');
  console.log('PASS invalid edit blocked, new scene, review and static export');
}

async function mobile(page) {
  await page.setViewportSize({width:390,height:844});
  await layout(page,['browse','review','import','showPreview','json']);
  await page.click('#browse');
  await layout(page,['category','search','closeNav','new']);
  await page.click('#closeNav');
  await page.click('#showPreview');
  await page.locator('#preview').getByText(original.lines[0].text).waitFor();
  await layout(page,['dismissPreview']);
  await shot(page, 'mobile');
  await page.click('#dismissPreview');
  await page.setViewportSize({width:1440,height:900});
  console.log('PASS mobile header, library and preview');
}

async function save(page, file, patch, content, before) {
  await welcome(page);
  await count(page,0);
  await mobile(page);
  const chooser = page.waitForEvent('filechooser');
  await page.click('#import');
  await (await chooser).setFiles(file);
  await count(page,2);
  await page.reload();
  await count(page,2);
  assert.deepEqual(hashes(content),before);
  await page.click('#review');
  const dialog = page.locator('#modal');
  const response = page.waitForResponse(r => r.url().endsWith('/apply'));
  await button(dialog,/save to checkout/i).click();
  const result = await response;
  assert.equal(result.status(),200, result.ok() ? '' : await result.text());
  await count(page,0);
  const after = hashes(content);
  for (const {path,value} of patch.changes) {
    assert.deepEqual(json(join(content,path)),value);
    assert.notEqual(after[path],before[path]);
    delete after[path];
  }
  const untouched = {...before};
  delete untouched[scene];
  assert.deepEqual(after,untouched);
  await page.reload();
  await welcome(page);
  await count(page,0);
  assert.equal(await field(page,'Opening line 1').inputValue(),edited);
  console.log('PASS import, reload, local save changed exactly the two intended records');
  await field(page, 'Opening line 1').fill('A later edit');
  await page.click('#review');
  fs.appendFileSync(join(content,scene), ' '); // Another writer touched the disposable copy.
  const concurrent = hashes(content);
  const retry = page.waitForResponse(r => r.url().endsWith('/apply'));
  await button(dialog,/save to checkout/i).click();
  assert.equal((await retry).status(),400);
  await dialog.locator('.act-error').waitFor();
  await count(page,1);
  assert.deepEqual(hashes(content),concurrent);
  await page.keyboard.press('Escape');
  assert.equal(await field(page,'Opening line 1').inputValue(), 'A later edit');
  console.log('PASS stale save rejected, concurrent bytes and browser draft preserved');
}

async function run() {
  const temp = fs.mkdtempSync(join(tmpdir(),'editor-test-'));
  const content = join(temp,'content');
  const file = join(temp,'patch.json');
  const before = hashes(source);
  let browser, server, page, exit;
  try {
    fs.cpSync(source,content,{recursive:true,dereference:true});
    server = spawn('python3',['-B','-c',serve,temp],{cwd:__dirname,stdio:['pipe','pipe','inherit']});
    exit = once(server,'exit');
    const [data] = await Promise.race([once(server.stdout,'data'),exit]);
    assert.ok(Buffer.isBuffer(data), 'Editor could not start');
    const url = 'http://127.0.0.1:'+Number(data)+'/nested/';
    browser = await chromium.launch();
    const errors = [];
    for (const local of [false,true]) {
      page = await browser.newPage({viewport:{width:1440,height:900}});
      page.setDefaultTimeout(12000);
      page.on('response', r => { if (r.status() >= 400 && !r.url().endsWith('/apply')) errors.push(r.status()+' '+r.url()); });
      page.on('pageerror', e => errors.push(e.message));
      page.on('dialog', d => d.accept());
      const posts = [];
      page.on('request', r => { if (r.method() !== 'GET') posts.push(r.url()); });
      const base = local ? 'http://127.0.0.1:8891/' : url;
      const catalog = page.waitForResponse(r => r.url() === base+'catalog.json');
      await page.goto(base);
      const snapshot = await (await catalog).json();
      assert.equal('token' in snapshot,local);
      if (local) {
        await save(page,file,json(file),content,before);
        assert.deepEqual(posts,[base+'apply',base+'apply']);
        assert.ok(!JSON.stringify(await page.evaluate(() => localStorage)).includes(snapshot.token));
      } else {
        await edit(page);
        await review(page,file);
        if (process.env.EDITOR_QA_DIR)
          fs.copyFileSync(file,join(process.env.EDITOR_QA_DIR,'patch.json'),fs.constants.COPYFILE_EXCL);
        assert.deepEqual(posts,[]);
        assert.deepEqual(hashes(content),before);
      }
      assert.deepEqual(errors,[]);
      await page.context().close();
    }
  } catch (e) {
    if (page && !page.isClosed()) {
      await shot(page,'failure').catch(()=>{});
      console.error((await page.locator('body').innerText()).slice(-900));
    }
    throw e;
  } finally {
    if (browser) await browser.close();
    if (server) {server.stdin.end(); await exit;}
    fs.rmSync(temp,{recursive:true,force:true});
    assert.deepEqual(hashes(source),before);
  }
}
run().catch(e => {console.error(e); process.exitCode = 1;});
