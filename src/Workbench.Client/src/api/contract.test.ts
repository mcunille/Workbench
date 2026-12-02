import { apiFetch } from './contract';

afterEach(() => vi.unstubAllGlobals());

it('preserves request identity and antiforgery without negotiating a beta revision', async () => {
  const body = '{"requestId":"same-id","draft":{"notes":"original"}}';
  const send = vi.fn<typeof fetch>(async () => new Response('{}'));
  vi.stubGlobal('fetch', send);
  const input = new Request('http://localhost/api/beta/purchase-order-drafts', { method: 'POST', body, headers: { 'X-CSRF-TOKEN': 'csrf' } });
  await apiFetch(input);
  await apiFetch(new URL('http://localhost/api/beta/items'));
  const requests = send.mock.calls.map(([request, init]) => new Request(request, init));
  for (const request of requests) {
    expect(request.headers.has('X-Workbench-Api-Revision')).toBe(false);
  }
  expect(requests[0].headers.get('X-CSRF-TOKEN')).toBe('csrf');
  expect(await requests[0].text()).toBe(body);
});

it('returns endpoint conflicts without freezing subsequent writes', async () => {
  const conflict = Response.json({ code: 'api_contract_unsupported' }, { status: 409 });
  const send = vi.fn<typeof fetch>().mockResolvedValueOnce(conflict).mockResolvedValueOnce(new Response('{}'));
  vi.stubGlobal('fetch', send);
  expect(await apiFetch('http://localhost/api/retired')).toBe(conflict);
  expect((await apiFetch('http://localhost/api/beta/items', { method: 'POST' })).ok).toBe(true);
  expect(send).toHaveBeenCalledTimes(2);
});
