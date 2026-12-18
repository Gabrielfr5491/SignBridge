import { Cloud } from './cloud';
describe('Supabase do SignBridge', () => {
  afterEach(() => {
    delete window.__SB_PUBLIC__;
    sessionStorage.clear();
    jest.restoreAllMocks();
  });
  it('recusa dados da conta sem sessão', async () => {
    await expect(new Cloud().account('home')).rejects.toThrow();
  });
  it('mantém o token fora das operações anônimas e remove a sessão ao sair', async () => {
    window.__SB_PUBLIC__ = { url: 'https://test.supabase.co', key: 'sb_publishable_test' };
    const post = jest
      .fn<ReturnType<typeof fetch>, Parameters<typeof fetch>>()
      .mockResolvedValue({
        ok: true,
        text: async () => JSON.stringify({ access_token: 'example', expires_in: 3600 }),
      } as Response);
    const previous = globalThis.fetch;
    globalThis.fetch = post;
    try {
      const cloud = new Cloud();
      await cloud.login('test@example.org', 'example', false);
      await cloud.account('home');
      expect(post.mock.calls[1][1]?.headers).toHaveProperty('Authorization', 'Bearer example');
      await cloud.visit('unit', 'example');
      expect(post.mock.calls[2][1]?.headers).not.toHaveProperty('Authorization');
      await cloud.logout();
      expect(new Cloud().session()).toBeNull();
    } finally {
      globalThis.fetch = previous;
    }
  });
});
