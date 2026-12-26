import React, { StrictMode } from 'react';
import { act, cleanup, render, waitFor } from '@testing-library/react';
import { MutationObserver, QueryClient } from '@tanstack/react-query';

import {
  clearQueryClient,
  createDisposableRouter,
  useDispose,
} from './cleanup';

const press = () => window.dispatchEvent(new Event('resize'));

describe('createDisposableRouter', () => {
  it('removes the listeners that the router added, and no others', () => {
    const host = jest.fn();
    const routerListener = jest.fn();
    const later = jest.fn();
    const destroy = jest.fn();
    window.addEventListener('resize', host);

    const { router, dispose } = createDisposableRouter(() => {
      window.addEventListener('resize', routerListener);
      document.addEventListener('scroll', routerListener, true);
      return { history: { destroy } };
    });
    window.addEventListener('resize', later);
    press();
    expect(router.history.destroy).toBe(destroy);
    expect(routerListener).toHaveBeenCalledTimes(1);

    dispose();
    press();
    document.dispatchEvent(new Event('scroll'));
    expect(routerListener).toHaveBeenCalledTimes(1);
    expect(destroy).toHaveBeenCalledTimes(1);
    expect(host).toHaveBeenCalledTimes(2);
    expect(later).toHaveBeenCalledTimes(2);
    window.removeEventListener('resize', host);
    window.removeEventListener('resize', later);
  });

  it('leaves the window as it was, also when the router fails', () => {
    const read = () =>
      Object.getOwnPropertyDescriptor(window, 'addEventListener');
    const before = read();
    expect(() =>
      createDisposableRouter(() => {
        throw new Error('No routes');
      })
    ).toThrow('No routes');
    expect(read()).toEqual(before);
  });
});

describe('useDispose', () => {
  function App({ dispose }: { dispose: () => void }) {
    useDispose(dispose);
    return null;
  }

  it('runs once when the component ends, also in StrictMode', async () => {
    const dispose = jest.fn();
    render(<App dispose={dispose} />, { wrapper: StrictMode });
    await act(async () => undefined);
    expect(dispose).not.toHaveBeenCalled();

    await act(async () => cleanup());
    expect(dispose).toHaveBeenCalledTimes(1);
  });
});

describe('clearQueryClient', () => {
  it('drops the data and the finished saves, and keeps a running save', async () => {
    const client = new QueryClient();
    client.setQueryData(['orders'], []);
    await new MutationObserver(client, {
      mutationKey: ['finished'],
      mutationFn: async () => 'ok',
    }).mutate();
    const save = jest.fn();
    const running = new MutationObserver(client, {
      mutationKey: ['running'],
      mutationFn: () => new Promise<string>(save),
    }).mutate();

    await waitFor(() => expect(save).toHaveBeenCalled());

    clearQueryClient(client);
    expect(client.getQueryCache().getAll()).toEqual([]);
    expect(client.isMutating({ mutationKey: ['running'] })).toBe(1);
    expect(client.getMutationCache().getAll()).toHaveLength(1);

    const [finish] = save.mock.calls[0];
    finish('saved');
    await expect(running).resolves.toBe('saved');
    client.clear();
  });
});
