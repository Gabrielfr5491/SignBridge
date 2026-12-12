import http from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, normalize, resolve } from 'node:path';

const DIST_DIR = resolve(import.meta.dirname, '..', 'dist', 'signbridge-frontend', 'browser');
const PORT = Number(process.env['E2E_FRONTEND_PORT'] ?? 4200);

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.mjs': 'application/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.wasm': 'application/wasm',
  '.glb': 'model/gltf-binary',
  '.task': 'application/octet-stream',
  '.png': 'image/png',
  '.svg': 'image/svg+xml',
  '.webm': 'video/webm',
  '.mp4': 'video/mp4',
  '.jpg': 'image/jpeg',
  '.vtt': 'text/vtt; charset=utf-8',
};

const server = http.createServer(async (req, res) => {
  try {
    const reqUrl = new URL(req.url ?? '/', `http://${req.headers.host ?? '127.0.0.1'}`);
    let pathname = decodeURIComponent(reqUrl.pathname);
    if (pathname === '/') {
      pathname = '/index.html';
    }

    const safePath = normalize(pathname).replace(/^(\.\.[/\\])+/, '');
    let filePath = resolve(join(DIST_DIR, safePath));
    if (!filePath.startsWith(DIST_DIR)) {
      res.writeHead(403);
      res.end('Forbidden');
      return;
    }

    let data;
    try {
      const st = await stat(filePath);
      if (st.isDirectory()) {
        filePath = join(filePath, 'index.html');
      }
      data = await readFile(filePath);
    } catch {
      if (pathname.startsWith('/assets/')) {
        res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
        res.end('Asset not found');
        return;
      }
      filePath = join(DIST_DIR, 'index.html');
      data = await readFile(filePath);
    }

    const ext = extname(filePath).toLowerCase();
    const headers = {
      'Content-Type': MIME_TYPES[ext] ?? 'application/octet-stream',
      'Cache-Control': 'no-store',
    };
    // The production static host supports byte ranges; match it for media seeking in QA.
    if (['.webm', '.mp4'].includes(ext)) {
      headers['Accept-Ranges'] = 'bytes';
      const range = req.headers.range;
      if (range) {
        const match = /^bytes=(\d*)-(\d*)$/.exec(range);
        const start = match?.[1] ? Number(match[1]) : Math.max(0, data.length - Number(match?.[2]));
        const end =
          match?.[1] && match[2] ? Math.min(Number(match[2]), data.length - 1) : data.length - 1;
        if (!match || (!match[1] && !match[2]) || !Number.isSafeInteger(start) || start > end) {
          res.writeHead(416, { ...headers, 'Content-Range': 'bytes */' + data.length });
          res.end();
          return;
        }
        res.writeHead(206, {
          ...headers,
          'Content-Range': 'bytes ' + start + '-' + end + '/' + data.length,
          'Content-Length': end - start + 1,
        });
        res.end(req.method === 'HEAD' ? undefined : data.subarray(start, end + 1));
        return;
      }
    }
    res.writeHead(200, { ...headers, 'Content-Length': data.length });
    res.end(req.method === 'HEAD' ? undefined : data);
  } catch (err) {
    res.writeHead(500, { 'Content-Type': 'text/plain; charset=utf-8' });
    res.end(String(err));
  }
});

server.listen(PORT, '127.0.0.1', () => {
  console.log(`Frontend dist server listening on http://127.0.0.1:${PORT}`);
});
