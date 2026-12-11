import { fireEvent, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { renderWithQuery } from '../test/renderWithQuery';
import { PwaControls } from './PwaControls';

const worker = vi.hoisted(() => ({ waiting: false, update: vi.fn(async () => undefined) }));
vi.mock('virtual:pwa-register/react', () => ({
  useRegisterSW: () => ({ needRefresh: [worker.waiting], updateServiceWorker: worker.update }),
}));

afterEach(() => {
  worker.waiting = false;
  worker.update.mockClear();
  vi.restoreAllMocks();
});

it('announces when the connection drops and links to saved favourites', () => {
  const online = vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(true);
  renderWithQuery(<PwaControls />);
  expect(screen.getByRole('status')).toBeEmptyDOMElement();

  online.mockReturnValue(false);
  fireEvent(window, new Event('offline'));
  expect(screen.getByRole('status')).toHaveTextContent('Du är offline – visar sparade platser');
  expect(screen.getByRole('link', { name: 'Mina favoriter' })).toHaveAttribute('href', '/favoriter');

  online.mockReturnValue(true);
  fireEvent(window, new Event('online'));
  expect(screen.getByRole('status')).toBeEmptyDOMElement();
});

it('applies a waiting worker when the user chooses to update', () => {
  worker.waiting = true;
  renderWithQuery(<PwaControls />);

  expect(screen.getByText('Ny version finns')).toBeVisible();
  expect(worker.update).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Uppdatera' }));
  expect(worker.update).toHaveBeenCalledOnce();
});

it('uses the browser install prompt only after the user clicks Installera appen', () => {
  renderWithQuery(<PwaControls />);
  expect(screen.queryByRole('button', { name: 'Installera appen' })).toBeNull();

  const prompt = vi.fn(async () => undefined);
  const event = Object.assign(new Event('beforeinstallprompt', { cancelable: true }), { prompt });
  fireEvent(window, event);
  expect(event.defaultPrevented).toBe(true);
  expect(prompt).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Installera appen' }));
  expect(prompt).toHaveBeenCalledOnce();
  expect(screen.queryByRole('button', { name: 'Installera appen' })).toBeNull();

  fireEvent(window, Object.assign(new Event('beforeinstallprompt'), { prompt }));
  fireEvent(window, new Event('appinstalled'));
  expect(screen.queryByRole('button', { name: 'Installera appen' })).toBeNull();
});
