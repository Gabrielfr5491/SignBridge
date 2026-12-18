import { appendFileSync } from 'node:fs';
const url = process.env.SUPABASE_URL?.trim().replace(/\/$/, '');
const key = process.env.SUPABASE_PUBLISHABLE_KEY?.trim();
if (url || key) {
  if (
    !/^https:\/\/[a-z0-9]+\.supabase\.co$/.test(url || '') ||
    !/^sb_publishable_[\w-]+$/.test(key || '')
  )
    throw Error('Use the Supabase project URL and publishable key together.');
  appendFileSync(
    'dist/signbridge-frontend/browser/config.js',
    '\n;window.__SB_PUBLIC__=' + JSON.stringify({ url, key }) + ';\n',
  );
}
