const { PGlite } = require('@electric-sql/pglite'),
  fs = require('fs'),
  assert = require('node:assert/strict');
(async () => {
  const db = new PGlite();
  await db.exec(
    "create role anon;create role authenticated;create schema auth; create table auth.users(id uuid primary key,email text,email_confirmed_at timestamptz);create function auth.uid() returns uuid language sql as 'select current_setting(''app.uid'')::uuid';",
  );
  for (const file of fs.readdirSync('supabase/migrations').sort())
    await db.exec(fs.readFileSync('supabase/migrations/' + file, 'utf8'));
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

  const record = async (op, code = null, arg = {}) =>
    (
      await db.query('select public.sb_record($1,$2,$3::jsonb) r', [op, code, JSON.stringify(arg)])
    ).rows[0].r;
  const recordings = async (op, arg = {}) =>
    (await db.query('select public.sb_recordings($1,$2::jsonb) r', [op, JSON.stringify(arg)]))
      .rows[0].r;
  const status = (code) => (error) => error.code === code;
  const uuid = () => require('node:crypto').randomUUID();
  const take = (phrase, frames = 20, id = uuid()) => ({
    id,
    phrase,
    data: Buffer.alloc(456 * frames, 7).toString('base64'),
  });
  const person = { consent: true, adult: true, version: 't', use: 'daily', hand: 'right' };
  await db.exec('reset role;set role anon');
  await assert.rejects(db.query('select * from sb_private.takes'));
  await assert.rejects(db.query('select * from sb_private.phrase_people'));
  await assert.rejects(recordings('summary'));
  await assert.rejects(record('join', null, { ...person, consent: false }), status('PT400'));
  await assert.rejects(record('join', null, { ...person, adult: false }), status('PT400'));
  await assert.rejects(record('next', uuid()), status('PT404'));
  const one = await record('join', null, { ...person, region: 'BA' });
  const two = await record('join', null, person);
  const all = { limit: 40 };
  let first = (await record('next', one)).phrases[0];
  assert.equal((await record('next', one)).phrases.length, 8);
  assert.equal((await record('next', one)).remaining, 46);
  const skipping = await record('next', one, { skip: [first.id] });
  assert.ok(!skipping.phrases.some((p) => p.id === first.id));
  assert.equal(skipping.remaining, 46);
  const saved = take(first.id);
  await record('save', one, saved);
  await record('save', one, saved); // A retry after a lost response is not a second take.
  assert.equal((await record('next', one)).recorded, 1);
  await assert.rejects(record('save', two, saved)); // Another person's take cannot be claimed.
  await record('undo', two, { id: saved.id });
  assert.equal((await record('next', one)).recorded, 1);
  await assert.rejects(record('save', one, take(first.id, 3)));
  await assert.rejects(record('save', one, take(first.id, 341)));
  await assert.rejects(record('save', one, take('inexistente')), status('PT400'));
  for (let i = 0; i < 4; i++) await record('save', one, take(first.id));
  await assert.rejects(record('save', one, take(first.id)), status('PT409'));
  assert.ok(!(await record('next', one, all)).phrases.some((p) => p.id === first.id));
  const last = (await record('next', two, all)).phrases.at(-2).id;
  for (let i = 0; i < 3; i++) await record('save', one, take(last));
  assert.equal((await record('next', two)).phrases[1].id, last); // One person already recorded it.

  await login(b);
  await assert.rejects(recordings('summary'), status('PT403'));
  await db.exec("reset role;insert into sb_private.admins values('" + b + "')");
  await login(b);
  let phrase = (await recordings('summary')).phrases[0];
  assert.deepEqual([phrase.people, phrase.takes, phrase.pending], [1, 5, 5]);
  assert.deepEqual(await recordings('export'), []);
  const listed = await recordings('takes', { phrase: first.id });
  assert.ok(!JSON.stringify(listed).includes(one)); // The deletion code is never shown.
  assert.equal(await recordings('take', { id: saved.id }), saved.data);
  await recordings('review', { id: saved.id, status: 'approved' });
  await assert.rejects(recordings('review', { id: saved.id, status: 'other' }));
  const [exported] = await recordings('export');
  assert.equal(exported.data, saved.data);
  assert.deepEqual(await recordings('export', { after: exported.id }), []);
  const signs = [
    { sign: 'AJUDAR', text: 'Ajudar' },
    { sign: 'SAÍDA&PORTA', text: 'Saída (porta)' },
  ];
  await recordings('open', { signs });
  await recordings('open', { signs }); // Opening the same signs again changes nothing.
  const opened = (await recordings('summary')).phrases.slice(46);
  assert.deepEqual(
    opened.map((p) => p.sign),
    ['AJUDAR', 'SAÍDA&PORTA'],
  );

  await db.exec('reset role;set role anon');
  for (let i = 0; i < 3; i++) await record('save', two, take(opened[0].id));
  await assert.rejects(record('save', two, take(opened[0].id)), status('PT409'));
  await assert.rejects(recordings('open', { signs }));
  await record('leave', one);
  await assert.rejects(record('next', one), status('PT404'));
  await login(b);
  assert.deepEqual(await recordings('takes', { phrase: first.id }), []);

  // Signs confirmed in the translator come only from who authorised it there, without a phrase of the list.
  const confirmed = (sign, text = sign, frames = 20) => ({ ...take(null, frames), sign, text });
  await db.exec('reset role;set role anon');
  const three = await record('join', null, person);
  await assert.rejects(record('save', three, confirmed('DOR')), status('PT403'));
  await assert.rejects(record('agree', three, { ...person, consent: false }), status('PT400'));
  await assert.rejects(record('save', three, confirmed('DOR')), status('PT403'));
  await assert.rejects(record('agree', three, { consent: true, adult: true }), status('PT400'));
  await assert.rejects(record('agree', uuid(), person), status('PT404'));
  assert.equal((await record('next', three)).translator, null);
  await record('agree', three, { ...person, version: 't2' });
  assert.equal((await record('next', three)).translator, 't2'); // The page asks again when its text changes.
  const pain = confirmed('DOR', 'Dor');
  await record('save', three, pain);
  await record('save', three, pain);
  await assert.rejects(record('save', three, confirmed('ABRA ESTE LINK')));
  await assert.rejects(record('save', three, confirmed('DOR', '')));
  await assert.rejects(record('save', three, confirmed('DOR', 'Dor', 3)));
  for (let i = 0; i < 4; i++) await record('save', three, confirmed('DOR', 'Dor'));
  await assert.rejects(record('save', three, confirmed('DOR', 'Dor')), status('PT409'));
  const four = await record('join', null, { ...person, translator: true });
  assert.equal((await record('next', four)).translator, 't');
  await record('save', four, confirmed('DOR', 'Dor'));
  const wrong = confirmed('ADIANTAR_NÃO', 'não adiantar');
  await record('save', four, wrong);
  assert.equal((await record('next', four)).recorded, 2);
  assert.equal((await record('next', four)).remaining, 48); // Nobody is asked to record them at /gravar.
  await record('undo', four, { id: wrong.id });

  await login(b);
  const { signs: said } = await recordings('summary');
  assert.deepEqual(said, [
    { sign: 'DOR', text: 'Dor', people: 2, takes: 6, pending: 6, approved: 0 },
  ]);
  const heard = await recordings('takes', { sign: 'DOR' });
  assert.equal(heard.length, 6);
  // The day is enough. The time could tell which visit it was.
  assert.ok(heard.every((t) => new Date(t.created) % 86400000 === 0));
  await recordings('review', { id: pain.id, status: 'approved' });
  assert.deepEqual(
    (await recordings('export')).map((t) => [t.sign, t.text, t.phrase, t.hand, t.data]),
    [['DOR', 'Dor', null, 'right', pain.data]],
  );
  await db.exec('reset role;set role anon');
  await record('leave', three);
  await login(b);
  assert.deepEqual(await recordings('export'), []);
  await db.close();
  console.log('db ok');
})().catch((e) => {
  console.error(e.message, e.where);
  process.exitCode = 1;
});
