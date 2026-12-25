// Serves the production builds on the ports that the host uses on localhost.
import { createReadStream, existsSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';

const distDir = fileURLToPath(new URL('../../dist', import.meta.url));

const ports = {
  store: 4201,
  checkout: 4202,
  account: 4203,
  admin: 4204,
  // The host is last, because Playwright waits for its port.
  host: 4200,
};

const contentTypes = {
  '.css': 'text/css',
  '.html': 'text/html',
  '.ico': 'image/x-icon',
  '.js': 'text/javascript',
  '.json': 'application/json',
  '.svg': 'image/svg+xml',
};

const isFile = (path) => existsSync(path) && statSync(path).isFile();

for (const [app, port] of Object.entries(ports)) {
  const root = join(distDir, app);
  const index = join(root, 'index.html');
  if (!isFile(index)) {
    console.error(`No build found for ${app}. Run "npm run build:prod" first.`);
    process.exit(1);
  }

  await new Promise((resolve) => {
    createServer((request, response) => {
      const { pathname } = new URL(request.url, 'http://localhost');
      let file = join(root, normalize(decodeURIComponent(pathname)));
      // A missing asset is a 404. A missing page is a client-side route.
      if (!isFile(file)) {
        if (extname(pathname)) {
          response.writeHead(404).end();
          return;
        }
        file = index;
      }
      response.writeHead(200, {
        'access-control-allow-origin': '*',
        'content-type':
          contentTypes[extname(file)] ?? 'application/octet-stream',
      });
      createReadStream(file).pipe(response);
    }).listen(port, resolve);
  });
  console.log(`${app}: http://localhost:${port}`);
}
