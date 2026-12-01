import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';

export const server = setupServer(
  http.get('*/api/beta/purchase-orders/:id/documents', () =>
    HttpResponse.json({ documents: [], orderVersion: 'AAAAAAAAAAA=' }),
  ),
  http.get('*/api/beta/items/:id/acquisition/:acquisitionId/documents', () =>
    HttpResponse.json({ documents: [], itemVersion: 'AAAAAAAAAAA=', acquisitionVersion: 'AAAAAAAAAAA=' }),
  ),
  http.get('*/api/beta/items/:id/acquisition', () =>
    HttpResponse.json({ acquisition: null, itemVersion: 'AAAAAAAAAAA=' }),
  ),
);
