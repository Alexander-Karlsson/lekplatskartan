import { screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { usePlaces } from './places';
import { renderWithQuery } from './test/renderWithQuery';

function QueryExample() {
  const query = usePlaces([12.10003, 58.20009, 12.50001, 58.46001], {
    kinds: ['playground', 'indoor_play'], facts: ['wheelchair', 'lit'],
  });
  return <output>{query.data?.type}</output>;
}

it('fetches a rounded view with canonical filter ordering', async () => {
  const fetcher = vi.fn(async () => Response.json({ type: 'FeatureCollection', features: [], truncated: false }));
  vi.stubGlobal('fetch', fetcher);
  renderWithQuery(<QueryExample />);
  expect(await screen.findByText('FeatureCollection')).toBeVisible();
  expect(fetcher).toHaveBeenCalledWith(
    '/api/places?kinds=indoor_play%2Cplayground&facts=lit%2Cwheelchair&bbox=12.1%2C58.2%2C12.5001%2C58.4601',
    { signal: expect.any(AbortSignal) },
  );
});
