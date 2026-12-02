import { http, HttpResponse } from 'msw';
import { server } from '../test/server';
import { createItem, getItems, ItemValidationError } from './items';
const request = {
  creationRequestId: '11111111-1111-1111-1111-111111111111',
  name: 'Sapphire',
  notes: null,
  location: null,
};
describe('Inventory API', () => {
  it('sends only the checked archive token with antiforgery and preserves authoritative errors', async () => {
    const { archiveItem, ItemConflictError, updateItem } = await import(
      './items'
    );
    let status = 200;
    server.use(
      http.get('*/api/beta/auth/antiforgery', () =>
        HttpResponse.json({ requestToken: 'csrf-test' }),
      ),
      http.post('*/api/beta/items/stone/archive', async ({ request }) => {
        expect(await request.json()).toEqual({
          expectedVersion: 'AAAAAAAAAAA=',
        });
        expect(request.headers.get('X-CSRF-TOKEN')).toBe('csrf-test');
        return HttpResponse.json(
          status === 200
            ? { id: 'stone', archivedAtUtc: '2026-09-07T01:00:00Z' }
            : status === 400
              ? { errors: { expectedVersion: ['Invalid version.'] } }
              : { code: 'item_archived' },
          { status },
        );
      }),
      http.put('*/api/beta/items/stone', () =>
        HttpResponse.json({ code: 'item_archived' }, { status: 409 }),
      ),
    );
    expect(
      (await archiveItem('stone', { expectedVersion: 'AAAAAAAAAAA=' }))
        .archivedAtUtc,
    ).toBeTruthy();
    status = 400;
    await expect(
      archiveItem('stone', { expectedVersion: 'AAAAAAAAAAA=' }),
    ).rejects.toBeInstanceOf(ItemValidationError);
    status = 409;
    await expect(
      archiveItem('stone', { expectedVersion: 'AAAAAAAAAAA=' }),
    ).rejects.toBeInstanceOf(ItemConflictError);
    await expect(
      updateItem('stone', {
        expectedVersion: 'AAAAAAAAAAA=',
        name: 'Draft',
        notes: null,
        location: null,
      }),
    ).rejects.toBeInstanceOf(ItemConflictError);
  });
  it('encodes literal search text and the page cursor independently', async () => {
    server.use(
      http.get('*/api/beta/items', ({ request }) => {
        const query = new URL(request.url).searchParams;
        expect(query.get('q')).toBe('stone %_[]\\ &+#');
        expect(query.get('cursor')).toBe('opaque+/=');
        return HttpResponse.json({ items: [], nextCursor: null });
      }),
    );
    await getItems('opaque+/=', 'stone %_[]\\ &+#');
  });
  it('sends the draft and antiforgery token through the generated contract', async () => {
    let received: unknown;
    let csrf: string | null = null;
    server.use(
      http.get('*/api/beta/auth/antiforgery', () =>
        HttpResponse.json({ requestToken: 'csrf-test' }),
      ),
      http.post('*/api/beta/items', async ({ request: incoming }) => {
        received = await incoming.json();
        csrf = incoming.headers.get('X-CSRF-TOKEN');
        return HttpResponse.json(
          {
            id: 'saved',
            name: 'Sapphire',
            notes: null,
            location: null,
            createdAtUtc: '2026-09-06T00:00:00Z',
          },
          { status: 201 },
        );
      }),
    );
    expect((await createItem(request)).id).toBe('saved');
    expect(received).toEqual(request);
    expect(csrf).toBe('csrf-test');
  });
  it('preserves authoritative create field validation', async () => {
    server.use(
      http.post('*/api/beta/items', () =>
        HttpResponse.json(
          { errors: { Name: ['Name is required.'] } },
          { status: 400 },
        ),
      ),
    );
    await expect(createItem(request)).rejects.toBeInstanceOf(
      ItemValidationError,
    );
  });
});

it('sends a checked update with antiforgery and preserves validation and conflict codes', async () => {
  const { updateItem, ItemConflictError } = await import('./items');
  const body = {
    expectedVersion: 'AAAAAAAAAAA=',
    name: 'Edited',
    notes: null,
    location: 'Tray',
  };
  let status = 200;
  server.use(
    http.get('*/api/beta/auth/antiforgery', () =>
      HttpResponse.json({ requestToken: 'csrf-test' }),
    ),
    http.put('*/api/beta/items/item', async ({ request }) => {
      expect(await request.json()).toEqual(body);
      expect(request.headers.get('X-CSRF-TOKEN')).toBe('csrf-test');
      return HttpResponse.json(
        status === 200
          ? { id: 'item', name: 'Edited', version: 'new' }
          : status === 400
            ? { errors: { Name: ['Required'] } }
            : { code: 'item_version_conflict' },
        { status },
      );
    }),
  );
  expect(await updateItem('item', body)).toMatchObject({
    id: 'item',
    name: 'Edited',
    version: 'new',
  });
  status = 400;
  await expect(updateItem('item', body)).rejects.toBeInstanceOf(
    ItemValidationError,
  );
  status = 409;
  await expect(updateItem('item', body)).rejects.toBeInstanceOf(
    ItemConflictError,
  );
});
it('encodes archived traversal and sends only a checked restore with antiforgery and actionable errors', async () => {
  const { getArchivedItems, restoreItem, ItemConflictError } =
    await import('./items');
  let status = 200;
  server.use(
    http.get('*/api/beta/auth/antiforgery', () =>
      HttpResponse.json({ requestToken: 'csrf-test' }),
    ),
    http.get('*/api/beta/items/archived', ({ request }) => {
      expect(new URL(request.url).searchParams.get('cursor')).toBe(
        'opaque+/=',
      );
      expect(new URL(request.url).searchParams.get('q')).toBe(
        'stone %_[]\\ &+#',
      );
      return HttpResponse.json({ items: [], nextCursor: null });
    }),
    http.post('*/api/beta/items/stone/restore', async ({ request }) => {
      expect(await request.json()).toEqual({
        expectedVersion: 'AAAAAAAAAAA=',
      });
      expect(request.headers.get('X-CSRF-TOKEN')).toBe('csrf-test');
      return HttpResponse.json(
        status === 200
          ? { id: 'stone', archivedAtUtc: null }
          : status === 400
            ? { errors: { expectedVersion: ['Invalid version.'] } }
            : { code: 'item_active' },
        { status },
      );
    }),
  );
  await getArchivedItems('opaque+/=', 'stone %_[]\\ &+#');
  expect(
    (await restoreItem('stone', { expectedVersion: 'AAAAAAAAAAA=' })).id,
  ).toBe('stone');
  status = 400;
  await expect(
    restoreItem('stone', { expectedVersion: 'AAAAAAAAAAA=' }),
  ).rejects.toBeInstanceOf(ItemValidationError);
  status = 409;
  await expect(
    restoreItem('stone', { expectedVersion: 'AAAAAAAAAAA=' }),
  ).rejects.toBeInstanceOf(ItemConflictError);
});
