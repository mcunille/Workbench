import { http, HttpResponse } from 'msw';
import { server } from '../test/server';

async function session() {
  vi.resetModules();
  return import('./serviceAdmin');
}

describe('service-admin authentication transport', () => {
  it('admin_login_refreshes_csrf', async () => {
    let signedIn = false;
    let loginToken: string | null = null;
    server.use(
      http.get('*/api/beta/service-admin/auth/antiforgery', () =>
        HttpResponse.json({ requestToken: signedIn ? 'admin-signed-in' : 'admin-anonymous' })),
      http.post('*/api/beta/service-admin/auth/login', ({ request }) => {
        loginToken = request.headers.get('X-CSRF-TOKEN');
        signedIn = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const admin = await session();
    await admin.signInServiceAdmin('curator@example.test', 'synthetic-password');
    const headers = await admin.serviceAdminMutationHeaders();
    expect(loginToken).toBe('admin-anonymous');
    expect(headers['X-CSRF-TOKEN']).toBe('admin-signed-in');
  });

  it('reads only the service-admin identity and treats an expired session as signed out', async () => {
    let expired = false;
    server.use(http.get('*/api/beta/service-admin/auth/me', () => expired
      ? new HttpResponse(null, { status: 401 })
      : HttpResponse.json({ accountId: 'admin-id', email: 'curator@example.test' })));
    const admin = await session();
    const identity = await admin.getServiceAdminIdentity();
    expired = true;
    const signedOut = await admin.getServiceAdminIdentity();
    expect(identity).toEqual({ accountId: 'admin-id', email: 'curator@example.test' });
    expect(signedOut).toBeNull();
  });

  it('signs out with admin antiforgery and drops the authenticated token', async () => {
    let signedOut = false;
    let logoutToken: string | null = null;
    server.use(
      http.get('*/api/beta/service-admin/auth/antiforgery', () =>
        HttpResponse.json({ requestToken: signedOut ? 'anonymous' : 'authenticated' })),
      http.post('*/api/beta/service-admin/auth/logout', ({ request }) => {
        logoutToken = request.headers.get('X-CSRF-TOKEN');
        signedOut = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const admin = await session();
    await admin.signOutServiceAdmin();
    const headers = await admin.serviceAdminMutationHeaders();
    expect(logoutToken).toBe('authenticated');
    expect(headers['X-CSRF-TOKEN']).toBe('anonymous');
  });

  it('rejects unavailable identity and login failures instead of claiming success', async () => {
    server.use(
      http.get('*/api/beta/service-admin/auth/me', () => new HttpResponse(null, { status: 503 })),
      http.get('*/api/beta/service-admin/auth/antiforgery', () => HttpResponse.json({ requestToken: 'anonymous' })),
      http.post('*/api/beta/service-admin/auth/login', () => new HttpResponse(null, { status: 401 })),
    );
    const admin = await session();
    await expect(admin.getServiceAdminIdentity()).rejects.toMatchObject({ status: 503 });
    await expect(admin.signInServiceAdmin('curator@example.test', 'incorrect')).rejects.toMatchObject({ status: 401 });
  });

  it('allows another antiforgery request after the first request fails', async () => {
    let available = false;
    server.use(http.get('*/api/beta/service-admin/auth/antiforgery', () => available
      ? HttpResponse.json({ requestToken: 'recovered' })
      : new HttpResponse(null, { status: 503 })));
    const admin = await session();
    await expect(admin.serviceAdminMutationHeaders()).rejects.toMatchObject({ status: 503 });
    available = true;
    const headers = await admin.serviceAdminMutationHeaders();
    expect(headers['X-CSRF-TOKEN']).toBe('recovered');
  });
});
