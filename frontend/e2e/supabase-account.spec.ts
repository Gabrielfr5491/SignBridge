import { expect, test } from '@playwright/test';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const org = 'cafed000-0000-4000-8000-000000000001';
const unit = 'cafed000-0000-4000-8000-000000000002';
const receipt = 'cafed000-0000-4000-8000-000000000003';
const room = 'cafed000-0000-4000-8000-000000000004';
const company = { id: org, title: 'Empresa de teste', manager: true };
const desk = { id: unit, title: 'Recepção de teste', topic: 'recepcao', enabled: true };

test('equipe entra na conta e atende a fila sem exigir cadastro do visitante', async ({
  browser,
}) => {
  const staff = await browser.newContext();
  const guest = await browser.newContext();
  let state: 'empty' | 'waiting' | 'claimed' | 'finished' = 'empty';
  const token = 'staff-test-token';
  try {
    for (const context of [staff, guest]) {
      await context.addInitScript((url) => {
        Object.assign(window, { __SB_PUBLIC__: { url, key: 'sb_publishable_test' } });
      }, base + '/test-supabase');
      await context.route('**/test-supabase/**', async (route) => {
        const req = route.request();
        const path = new URL(req.url()).pathname;
        const body = req.postDataJSON();
        const respond = (json: unknown, status = 200) => route.fulfill({ json, status });
        if (path.endsWith('/token')) {
          expect(context).toBe(staff);
          expect(body.email).toBe('equipe@example.invalid');
          return respond({ access_token: token, expires_in: 3600 });
        }
        if (path.endsWith('/logout')) {
          expect(req.headers()['authorization']).toBe('Bearer ' + token);
          return route.fulfill({ status: 204 });
        }
        if (path.endsWith('/sb_visit')) {
          expect(req.headers()['authorization']).toBeUndefined();
          const info = { company: company.title, unit: desk.title, topic: desk.topic };
          if (body.op === 'unit' && body.code === unit) return respond(info);
          if (body.op === 'request' && body.code === unit) {
            state = 'waiting';
            return respond(receipt);
          }
          if (body.op === 'status' && body.code === receipt) {
            return respond(
              state === 'finished' ? null : { ...info, room: state === 'claimed' ? room : null },
            );
          }
        }
        if (path.endsWith('/sb_account')) {
          expect(req.headers()['authorization']).toBe('Bearer ' + token);
          if (body.op === 'home') return respond({ companies: [company], slots: {}, admin: false });
          if (body.op === 'board') {
            expect(body.arg.org).toBe(org);
            const tickets =
              state === 'waiting' || state === 'claimed'
                ? [
                    {
                      id: 'ticket',
                      unit: desk.title,
                      topic: desk.topic,
                      created: '2026-12-18T15:00:00Z',
                      started: state === 'claimed' ? '2026-12-18T15:01:00Z' : null,
                      room: state === 'claimed' ? room : null,
                    },
                  ]
                : [];
            return respond({
              units: [desk],
              team: [],
              tickets,
              report: { total: state === 'finished' ? 1 : 0, minutes: 0 },
              days: [],
            });
          }
          if (body.op === 'claim') {
            expect(body.arg.id).toBe('ticket');
            state = 'claimed';
            return respond(room);
          }
          if (body.op === 'finish') {
            expect(body.arg.id).toBe('ticket');
            state = 'finished';
            return respond(true);
          }
        }
        return respond({ error: 'unexpected test request' }, 400);
      });
    }

    const visitor = await guest.newPage();
    await visitor.goto(base + '/fila/' + unit);
    await expect(visitor.getByText('Você pode entrar sem conta.', { exact: false })).toBeVisible();
    await visitor.getByRole('button', { name: 'Entrar na fila' }).click();
    await expect(visitor.getByText('Você está na fila.', { exact: false })).toBeVisible();
    await expect(visitor).toHaveURL(new RegExp('#' + receipt + '$'));
    await expect(visitor.getByRole('link', { name: 'Entrar na conversa' })).toHaveCount(0);

    const operator = await staff.newPage();
    await operator.goto(base + '/conta');
    await operator.getByLabel('E-mail').fill('equipe@example.invalid');
    await operator.getByLabel('Senha').fill('senha-ficticia');
    await operator.getByRole('button', { name: 'Entrar', exact: true }).click();
    await operator.getByRole('button', { name: 'Empresa de teste · Gestão' }).click();
    await operator.getByRole('button', { name: 'Gerar QR Code' }).click();
    await expect(
      operator.getByRole('img', { name: 'QR Code para a fila da unidade' }),
    ).toHaveAttribute('src', /^data:image\/png;base64,/);
    await operator.getByRole('button', { name: 'Assumir atendimento' }).click();
    const roomId = '#sb-' + room.replaceAll('-', '');
    await expect(operator.getByRole('link', { name: 'Abrir sala em outra aba' })).toHaveAttribute(
      'href',
      '/demonstracao/ao-vivo?cenario=recepcao&papel=equipe' + roomId,
    );
    await visitor.reload();
    await expect(
      visitor.getByText('não verifica quem está na sala', { exact: false }),
    ).toBeVisible();
    await expect(visitor.getByRole('link', { name: 'Entrar na conversa' })).toHaveAttribute(
      'href',
      '/demonstracao/ao-vivo?cenario=recepcao&papel=visitante' + roomId,
    );
    await operator.getByRole('button', { name: 'Finalizar na fila' }).click();
    await expect(operator.getByText('1 atendimentos concluídos')).toBeVisible();
    await visitor.reload();
    await expect(visitor.getByText(/Fila indisponível ou atendimento encerrado/)).toBeVisible();
    await operator.getByRole('button', { name: 'Sair', exact: true }).click();
    await expect(operator.getByRole('heading', { name: 'Entre no SignBridge' })).toBeVisible();
  } finally {
    await Promise.all([staff.close(), guest.close()]);
  }
});
