import { screen, within } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { renderWithQuery } from '../test/renderWithQuery';
import { PlacesPanel } from './PlacesPanel';

it('renders a named places panel with a Swedish empty state', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response()));
  renderWithQuery(<PlacesPanel />);

  const panel = screen.getByRole('region', { name: 'Lekplatser' });
  expect(within(panel).getByText('Inga lekplatser i kartvyn')).toBeVisible();
  expect(await within(panel).findByText('API:t är online')).toBeVisible();
});
