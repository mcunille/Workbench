// @vitest-environment node
import { vi } from 'vitest';
vi.stubGlobal('window', { location: { origin: 'http://localhost:3000' } });
vi.mock('./auth', async importOriginal => ({ ...await importOriginal<typeof import('./auth')>(), mutationHeaders: vi.fn(async () => ({ 'X-CSRF-TOKEN': 'csrf' })) }));
const { prepareExport } = await import('./export');
const filename = 'workbench-records-v2-all-20260908T123456Z.csv';
const headers = { 'Content-Type': 'text/csv; charset=utf-8', 'Content-Length': '8', 'Content-Disposition': `attachment; filename="${filename}"` };
afterEach(() => vi.unstubAllGlobals());
beforeEach(() => vi.stubGlobal('window', { location: { origin: 'http://localhost:3000' } }));

const zipHeaders = { ...headers, 'Content-Type': 'application/zip', 'Content-Disposition': 'attachment; filename="workbench-package-v2-all-20260908T123456Z.zip"' };
it.each(['csv', 'zip'] as const)('rejects an unexpected legacy %s producer version', async format => {
  const expectedHeaders = format === 'zip' ? zipHeaders : headers;
  vi.stubGlobal('fetch', vi.fn(async () => new Response('complete', { headers: {
    ...expectedHeaders, 'Content-Disposition': expectedHeaders['Content-Disposition'].replace('-v2-', '-v1-'),
  } })));
  await expect(prepareExport('all', new AbortController().signal, format)).rejects.toThrow('could not be verified');
});
it('accepts ZIP bytes above the standalone CSV bound', async () => {
  const bytes = new Uint8Array(32 * 1024 * 1024 + 1);
  vi.stubGlobal('fetch', vi.fn(async () => new Response(bytes, { headers: { ...zipHeaders, 'Content-Length': String(bytes.length) } })));
  expect((await prepareExport('all', new AbortController().signal, 'zip'))?.blob.size).toBe(bytes.length);
});
it('prepares ZIP through its endpoint with the complete attachment contract', async () => {
  const fetchMock = vi.fn<typeof fetch>(async () => new Response('complete', { headers: zipHeaders }));
  vi.stubGlobal('fetch', fetchMock);
  const result = await prepareExport('all', new AbortController().signal, 'zip');
  expect(String(fetchMock.mock.calls[0][0])).toBe('http://localhost:3000/api/beta/items/export-package');
  expect(fetchMock).toHaveBeenCalledWith(expect.any(URL), expect.objectContaining({ body: '{"scope":"all"}' }));
  expect(new Headers(fetchMock.mock.calls[0][1]?.headers).get('Accept')).toBe('application/zip');
  expect(result?.filename).toBe('workbench-package-v2-all-20260908T123456Z.zip');
  expect(await result?.blob.text()).toBe('complete');
});

it.each([
  { ...zipHeaders, 'Content-Type': 'text/csv' },
  { ...zipHeaders, 'Content-Type': 'application/zip-malformed' },
  { ...zipHeaders, 'Content-Length': '134217729' },
  { ...zipHeaders, 'Content-Length': '9' },
  { ...zipHeaders, 'Content-Disposition': headers['Content-Disposition'] },
  { ...zipHeaders, 'Content-Disposition': 'attachment; filename="../package.zip"' },
])('rejects unverified package responses %#', async invalidHeaders => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response('complete', { headers: invalidHeaders })));
  await expect(prepareExport('all', new AbortController().signal, 'zip')).rejects.toThrow();
});

it('posts explicit scope with antiforgery and accepts only the fully read file', async () => {
  const fetchMock = vi.fn<typeof fetch>(async () => new Response('complete', { headers }));
  vi.stubGlobal('fetch', fetchMock);
  const signal = new AbortController().signal;
  const result = await prepareExport('all', signal);
  expect(fetchMock).toHaveBeenCalledWith(expect.any(URL), expect.objectContaining({ method: 'POST', body: '{"scope":"all"}', signal, cache: 'no-store', credentials: 'same-origin' }));
  expect(new Headers(fetchMock.mock.calls[0][1]?.headers).get('X-CSRF-TOKEN')).toBe('csrf');
  expect(await result?.blob.text()).toBe('complete');
  expect(result?.filename).toBe(filename);
});

it('preserves the server error status for accessible feedback', async () => {
  const status = 503;
  vi.stubGlobal('fetch', vi.fn(async () => new Response('{}', { status, headers: { 'Content-Type': 'application/problem+json' } })));
  await expect(prepareExport('active', new AbortController().signal)).rejects.toMatchObject({ status });
});

it('recognizes an empty collection', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 204 })));
  await expect(prepareExport('all', new AbortController().signal)).resolves.toBeNull();
});

it.each([
  { ...headers, 'Content-Type': 'text/html' },
  { ...headers, 'Content-Type': 'text/csv-malformed' },
  { ...headers, 'Content-Length': '9' },
  { ...headers, 'Content-Length': '0' },
  { ...headers, 'Content-Length': '33554433' },
  { ...headers, 'Content-Length': '' },
  { ...headers, 'Content-Disposition': 'attachment; filename="private-name.csv"' },
  { ...headers, 'Content-Disposition': 'attachment; filename="workbench-records-v2-active-20260908T123456Z.csv"' },
])('rejects a malformed or incomplete response %#', async invalidHeaders => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response('complete', { headers: invalidHeaders })));
  await expect(prepareExport('all', new AbortController().signal)).rejects.toThrow();
});

it('rejects a partial-content success even when its advertised length matches', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response('complete', { status: 206, headers })));
  await expect(prepareExport('all', new AbortController().signal)).rejects.toThrow();
});

it.each(['csv', 'zip'] as const)('rejects a %s body read failure and cancellation after headers', async format => {
  const body = new ReadableStream({ start(controller) { controller.error(new Error('disconnected')); } });
  const responseHeaders = format === 'zip' ? zipHeaders : headers;
  vi.stubGlobal('fetch', vi.fn(async () => new Response(body, { headers: responseHeaders })));
  await expect(prepareExport('all', new AbortController().signal, format)).rejects.toThrow('disconnected');
  const controller = new AbortController();
  vi.stubGlobal('fetch', vi.fn(async () => { controller.abort(); return new Response('complete', { headers: responseHeaders }); }));
  await expect(prepareExport('all', controller.signal, format)).rejects.toThrow();
});
