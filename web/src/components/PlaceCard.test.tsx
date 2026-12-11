import { screen } from '@testing-library/react';
import { expect, it } from 'vitest';
import { renderWithQuery } from '../test/renderWithQuery';
import { PlaceCard } from './PlaceCard';

it('formats common OSM facts in Swedish with attribution and directions', () => {
  const importedAt = '2026-12-11T00:00:00Z';
  renderWithQuery(<PlaceCard place={{
    id: '1', slug: 'angen', name: 'Ängen', kind: 'playground', municipalityCode: '1488', municipalityName: 'Trollhättan',
    lat: 58.31, lon: 12.22, source: 'osm', sourceLicense: 'ODbL', sourceAttribution: '© OpenStreetMap contributors',
    directionsUrl: 'https://www.google.com/maps/dir/?api=1&destination=58.31,12.22',
    facts: [{
      source: 'osm', sourceRef: 'osm:node/1', license: 'ODbL', attribution: '© OpenStreetMap contributors', importedAt,
      values: [
        { key: 'wheelchair', value: 'yes', importedAt },
        { key: 'surface', value: 'sand', importedAt },
        { key: 'playground:swing', value: 'yes', importedAt },
      ],
    }],
  }} />);
  expect(screen.getByText('Enligt OpenStreetMap:')).toBeVisible();
  expect(screen.getByText('Rullstolsanpassad')).toBeVisible();
  expect(screen.getByText('Gunga')).toBeVisible();
  expect(screen.getByText('Sand')).toBeVisible();
  expect(screen.getAllByText('Ja')).toHaveLength(2);
  expect(screen.getByText('© OpenStreetMap contributors (ODbL)')).toBeVisible();
  expect(screen.getByRole('button', { name: 'Föreslå ändring' })).toBeVisible();
  expect(screen.getByRole('button', { name: 'Rapportera' })).toBeVisible();
  const link = screen.getByRole('link', { name: 'Vägbeskrivning' });
  expect(link).toHaveAttribute('target', '_blank');
  expect(link).toHaveAttribute('href', 'https://www.google.com/maps/dir/?api=1&destination=58.31,12.22');
});
