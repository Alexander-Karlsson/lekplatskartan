import { screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { renderWithQuery } from '../test/renderWithQuery';
import { ApiStatus } from './ApiStatus';

it('reports a successful liveness response', async () => {
  const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 200 }));
  vi.stubGlobal('fetch', fetchMock);

  renderWithQuery(<ApiStatus />);

  expect(await screen.findByText('API:t är online')).toHaveAttribute('role', 'status');
  expect(fetchMock).toHaveBeenCalledWith('/health', { signal: expect.any(AbortSignal) });
});

it('reports an unsuccessful liveness response', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 503 })));

  renderWithQuery(<ApiStatus />);

  expect(await screen.findByText('API:t är otillgängligt')).toHaveAttribute('role', 'status');
});
