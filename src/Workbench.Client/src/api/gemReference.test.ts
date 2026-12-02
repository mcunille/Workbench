import { http, HttpResponse } from 'msw';
import { server } from '../test/server';
import { browseGems, getGem } from './gemReference';
import * as gems from './gemReference';
import type { components } from './generated';

it('reads tenant-effective pages and preserves qualified identities and filters', async () => {
  let received: URLSearchParams | undefined;
  server.use(
    http.get('*/api/beta/gem-reference', ({ request }) => {
      received = new URL(request.url).searchParams;
      return HttpResponse.json({ entries: [], nextCursor: 'next' });
    }),
    http.get('*/api/beta/gem-reference/same', ({ request }) => HttpResponse.json({ commonName: new URL(request.url).searchParams.get('origin') === 'tenant' ? 'My ruby' : 'Ruby' })),
  );
  const page = await browseGems({ query: 'ruby & red', materialKind: 'mineral', group: 'Corundum', cursor: 'opaque+/=' });
  const tenant = await getGem('same', 'tenant');
  const shared = await getGem('same', 'workbench');
  expect(Object.fromEntries(received!)).toEqual({ query: 'ruby & red', materialKind: 'mineral', group: 'Corundum', cursor: 'opaque+/=' });
  expect(page.nextCursor).toBe('next');
  expect(tenant.commonName).toBe('My ruby');
  expect(shared.commonName).toBe('Ruby');
});

it.each([400, 401, 403, 404, 503])('preserves effective read failure %s for recovery', async status => {
  server.use(http.get('*/api/beta/gem-reference/missing', () => HttpResponse.json({ title: 'Unavailable' }, { status })));
  await expect(getGem('missing', 'tenant')).rejects.toMatchObject({ status, problem: { title: 'Unavailable' } });
});

it('cancels an obsolete effective read', async () => {
  const controller = new AbortController();
  controller.abort();
  await expect(browseGems({}, controller.signal)).rejects.toMatchObject({ name: 'AbortError' });
});

it('sends tenant mutations with stable identity, composite versions and tenant antiforgery', async () => {
  const content: components['schemas']['GemReferenceContent'] = { id: 'stable', materialKind: 'mineral', commonName: 'My gem', group: null, species: 'Corundum', variety: null, description: null, aliases: [], sources: [], notableLocality: null, isRetired: false, retirementExplanation: null, redirectEntryId: null };
  const effectiveVersion = { sharedRowVersion: 'shared', tenantRowVersion: 'tenant' };
  const overrides = { description: { state: 'clear', value: null, sources: [] } };
  const observed: { path: string; body: unknown; csrf: string | null }[] = [];
  const handler = async ({ request }: { request: Request }) => {
    observed.push({ path: new URL(request.url).pathname, body: await request.json(), csrf: request.headers.get('X-CSRF-TOKEN') });
    return HttpResponse.json({ id: 'stable', commonName: 'Saved' });
  };
  server.use(http.get('*/api/beta/auth/antiforgery', () => HttpResponse.json({ requestToken: 'gem-csrf' })), http.post('*/api/beta/gem-reference/*', handler), http.put('*/api/beta/gem-reference/*', handler));
  await gems.createTenantGem(content);
  await gems.updateTenantGem('stable', content, effectiveVersion);
  await gems.saveGemOverrides('stable', overrides, effectiveVersion);
  await gems.resetGem('stable', 'description', effectiveVersion);
  await gems.setTenantGemArchived('stable', true, effectiveVersion);
  await gems.setTenantGemArchived('stable', false, effectiveVersion);
  expect(observed.map(item => item.path.replace('/api/beta/gem-reference', ''))).toEqual(['/tenant-entries', '/tenant-entries/stable', '/stable/overrides', '/stable/reset', '/tenant-entries/stable/archive', '/tenant-entries/stable/restore']);
  expect(observed.map(item => item.body)).toEqual([content, { content, effectiveVersion }, { overrides, effectiveVersion }, { field: 'description', effectiveVersion }, { effectiveVersion }, { effectiveVersion }]);
  expect(observed.every(item => item.csrf === 'gem-csrf')).toBe(true);
});

it.each([400, 403, 404, 409])('preserves tenant write problem %s and current entry for explicit reconciliation', async status => {
  const problem = { code: 'stale_entry', errors: { species: ['Review species.'] }, current: { id: 'entry', commonName: 'Current' } };
  server.use(http.get('*/api/beta/auth/antiforgery', () => HttpResponse.json({ requestToken: 'csrf' })), http.post('*/api/beta/gem-reference/entry/reset', () => HttpResponse.json(problem, { status })));
  await expect(gems.resetGem('entry', null, { sharedRowVersion: 'shared', tenantRowVersion: null })).rejects.toMatchObject({ status, problem });
});

it('includes archived entries explicitly without losing the search cursor', async () => {
  let query: URLSearchParams | undefined;
  server.use(http.get('*/api/beta/gem-reference', ({ request }) => { query = new URL(request.url).searchParams; return HttpResponse.json({ entries: [], nextCursor: null }); }));
  await browseGems({ includeArchived: true, cursor: 'archive-cursor' });
  expect(Object.fromEntries(query!)).toEqual({ includeArchived: 'true', cursor: 'archive-cursor' });
});
