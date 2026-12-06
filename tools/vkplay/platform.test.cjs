const { test } = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const source = fs.readFileSync(path.join(__dirname, 'platform.js'), 'utf8');
const flush = () => new Promise(resolve => setImmediate(resolve));
function boot(config = {}, iframeApi) {
  const scripts = [], messages = [], listeners = {}, timers = new Map();
  let timerId = 0;
  const document = {
    hidden: false, documentElement: {},
    addEventListener(name, fn) { listeners[name] = fn; },
    head: { appendChild(script) { scripts.push(script); } },
    body: { appendChild() {} }, getElementById() { return null; },
    createElement() { return { style: {}, setAttribute() {}, remove() {} }; }
  };
  const window = { CastlesVKPlayConfig: config, location: { search: '' }, iframeApi };
  vm.runInNewContext(source, {
    window, document, navigator: { language: 'ru-RU' }, URLSearchParams,
    console: { warn() {} },
    setTimeout(fn, ms) { timers.set(++timerId, { fn, ms }); return timerId; },
    clearTimeout(id) { timers.delete(id); }
  });
  const p = window.CastlesPlatform;
  p.unity = { SendMessage(...args) { messages.push(args); } };
  return { p, scripts, messages, listeners, document, timers };
}
test('unconfigured preview starts without SDK requests or fake rewards', () => {
  const b = boot();
  assert.equal(b.p.ready, true);
  assert.equal(b.p.connected, false);
  assert.equal(b.scripts.length, 0);
  b.p.showRewarded(); b.p.showRewarded();
  assert.deepEqual(b.messages.map(m => m[2]), ['error', 'error']);
  assert.equal(b.p.cloud, null);
});
test('configured project uses VK Play handshake and reads login status', async () => {
  let callbacks, reads = 0;
  const b = boot({ gmrid: '123456' }, cb => {
    callbacks = cb;
    return Promise.resolve({ getLoginStatus() { reads++; callbacks.getLoginStatusCallback({ loginStatus: 2 }); } });
  });
  assert.equal(b.scripts[0].src, 'https://vkplay.ru/app/123456/static/mailru.core.js');
  b.scripts[0].onload();
  await flush();
  assert.equal(b.p.ready, true);
  assert.equal(b.p.connected, true);
  assert.equal(b.p.name, 'vkplay');
  assert.equal(callbacks.appid, 123456);
  assert.equal(reads, 1);
  assert.equal(b.p.loginStatus.loginStatus, 2);
});
test('SDK failure allows local play and a late handshake cannot change startup mode', async () => {
  let resolve;
  const b = boot({ gmrid: '123' }, () => new Promise(r => { resolve = r; }));
  b.scripts[0].onload();
  [...b.timers.values()].find(t => t.ms === 4000).fn();
  assert.equal(b.p.ready, true);
  resolve({ getLoginStatus() { throw Error('must not run'); } });
  await flush();
  assert.equal(b.p.connected, false);
  assert.equal(b.p.name, 'vkplay-preview');
});
test('network error, missing API and rejected handshake all settle', async () => {
  const network = boot({ gmrid: '123' }); network.scripts[0].onerror();
  assert.equal(network.p.ready, true);
  const missing = boot({ gmrid: '123' }); missing.scripts[0].onload();
  assert.equal(missing.p.ready, true);
  const rejected = boot({ gmrid: '123' }, () => Promise.reject(Error('offline')));
  rejected.scripts[0].onload(); await flush();
  assert.equal(rejected.p.ready, true);
  assert.equal(rejected.p.connected, false);
});
test('tab visibility and initial hidden state propagate to Unity', () => {
  const b = boot(); b.document.hidden = true;
  b.p.gameReady(); b.listeners.visibilitychange();
  b.document.hidden = false; b.listeners.visibilitychange();
  assert.deepEqual(b.messages.map(m => m.slice(1)), [['OnHidden','1'],['OnHidden','1'],['OnHidden','0']]);
});
