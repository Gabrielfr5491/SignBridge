const { PGlite } = require('@electric-sql/pglite'),
  fs = require('fs'),
  assert = require('node:assert/strict');
(async () => {
  const db = new PGlite();
  await db.exec(
    "create role anon;create role authenticated;create schema auth; create table auth.users(id uuid primary key,email text,email_confirmed_at timestamptz);create function auth.uid() returns uuid language sql as 'select current_setting(''app.uid'')::uuid';",
  );
  await db.exec(fs.readFileSync('supabase/migrations/202612180001_signbridge.sql', 'utf8'));
  let [a, b, c] = (
    await db.query(
      "insert into auth.users select gen_random_uuid(),i||'@test.invalid',now() from generate_series(1,3) i returning id",
    )
  ).rows.map((x) => x.id);
  const login = (id) => db.exec("reset role;set role authenticated;set app.uid='" + id + "'");
  const call = async (op, arg = {}) =>
    (await db.query('select public.sb_account($1,$2::jsonb) r', [op, JSON.stringify(arg)])).rows[0]
      .r;
  const visit = async (op, code) =>
    (await db.query('select public.sb_visit($1,$2) r', [op, code])).rows[0].r;
  await login(a);
  let org = await call('create', { title: 'Empresa' });
  await call('unit', { org, title: 'Balcão', topic: 'hospital' });
  let id = (await call('board', { org })).units[0].id;
  await assert.rejects(call('save', { slot: 'hospital', data: {} }));
  await call('save', { slot: 'hospital', data: { test: true }, consent: true });
  await call('add', { org, email: '2@test.invalid' });
  await login(c);
  await assert.rejects(call('board', { org }));
  assert.equal(await call('read', { slot: 'hospital' }), null);
  await db.exec('reset role;set role anon');
  await assert.rejects(call('home'));
  await assert.rejects(db.query('select * from sb_private.tickets'));
  let key = await visit('request', id);
  assert.equal((await visit('status', key)).room, null);
  await login(b);
  await assert.rejects(call('unit', { org, title: 'Extra', topic: 'loja' }));
  await assert.rejects(call('admin'));
  let t = (await call('board', { org })).tickets[0];
  let room = await call('claim', { org, id: t.id });
  assert.equal((await visit('status', key)).room, room);
  await login(a);
  await assert.rejects(call('claim', { org, id: t.id }));
  assert.equal((await call('board', { org })).tickets[0].room, null);
  await call('finish', { org, id: t.id });
  assert.equal(await visit('status', key), null);
  assert.equal((await call('board', { org })).report.total, 1);
  await call('remove', { org, id: b });
  await login(b);
  await assert.rejects(call('board', { org }));
  await db.close();
  console.log('db ok');
})().catch((e) => {
  console.error(e.message, e.where);
  process.exitCode = 1;
});
