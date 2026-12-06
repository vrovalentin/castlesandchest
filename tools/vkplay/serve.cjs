// Local preview only. Usage: node tools/vkplay/serve.cjs <preview-web-folder>
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
if (!process.argv[2]) throw Error('Pass the preview web folder.');
const root = fs.realpathSync(process.argv[2]);
const port = Number(process.argv[3] || 8091);
if (!Number.isInteger(port) || port < 1024 || port > 65535) throw Error('Invalid preview port.');
if (!fs.existsSync(path.join(root, 'vkplay-config.js'))) throw Error('Expected a VK Play preview folder.');
const types = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.wasm': 'application/wasm' };
http.createServer((req, res) => {
  try {
    const url = new URL(req.url, 'http://127.0.0.1');
    const file = path.resolve(root, '.' + decodeURIComponent(url.pathname === '/' ? '/index.html' : url.pathname));
    if (!file.startsWith(root + path.sep)) { res.writeHead(403); res.end(); return; }
    const real = fs.realpathSync(file);
    const stat = fs.statSync(real);
    if (!real.startsWith(root + path.sep) || !stat.isFile()) { res.writeHead(403); res.end(); return; }
    res.writeHead(200, { 'Content-Type': types[path.extname(real)] || 'application/octet-stream', 'Content-Length': stat.size, 'Cache-Control': 'no-store' });
    fs.createReadStream(real).pipe(res);
  } catch { res.writeHead(404); res.end('Not found'); }
}).listen(port, '127.0.0.1', () => console.log(`VK Play preview: http://127.0.0.1:${port}/`));
