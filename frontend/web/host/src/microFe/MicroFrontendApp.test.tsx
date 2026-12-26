import React, { useEffect, useState } from 'react';
import { act, cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { createAppInjector } from '@ecommerce-platform/app-injector';
import type { AppInjectorProps } from '@ecommerce-platform/app-injector';
import { loadRemote } from '@module-federation/runtime';

import { useAppConfig } from '../context/AppConfigContext';
import MicroFrontendApp from './MicroFrontendApp';

jest.mock('@module-federation/runtime', () => ({
  init: jest.fn(),
  loadRemote: jest.fn(),
}));
jest.mock('../context/AppConfigContext', () => ({ useAppConfig: jest.fn() }));

/** The remote apps that are alive, by name. */
let alive: string[];
let starts: string[];
let errors: jest.SpyInstance;

function createRemote(name: string) {
  function RemoteApp({ config }: AppInjectorProps) {
    const [startedAs] = useState(config?.appContext?.user?.username);
    useEffect(() => {
      starts.push(name);
      alive.push(name);
      return () => {
        alive = alive.filter((other) => other !== name);
      };
    }, []);
    return (
      <p>
        {name}: {config?.appContext?.user?.username ?? 'guest'}, started as{' '}
        {startedAs ?? 'guest'}, at {config?.appContext?.basePath}
      </p>
    );
  }
  return { default: createAppInjector(RemoteApp) };
}

function signIn(username?: string) {
  jest.mocked(useAppConfig).mockReturnValue({
    config: { appContext: { user: username ? { username } : null } },
  } as unknown as ReturnType<typeof useAppConfig>);
}

const page = (appName?: string) => (
  <MemoryRouter>
    {appName ? <MicroFrontendApp appName={appName} /> : <p>home</p>}
  </MemoryRouter>
);

const wait = (ms: number) =>
  act(() => new Promise<void>((resolve) => setTimeout(resolve, ms)));

/** Shows a page and changes it later. Each app has a React root of its own. */
function open(appName: string) {
  const { rerender } = render(page(appName));
  return (next?: string) => act(async () => rerender(page(next)));
}

describe('MicroFrontendApp', () => {
  beforeEach(() => {
    alive = [];
    starts = [];
    signIn();
    errors = jest.spyOn(console, 'error').mockImplementation(() => undefined);
    jest.spyOn(console, 'log').mockImplementation(() => undefined);
    jest
      .mocked(loadRemote)
      .mockImplementation(async (id) => createRemote(id.split('/')[0]));
  });

  afterEach(async () => {
    await act(async () => cleanup());
    jest.restoreAllMocks();
  });

  it('ends the app when the customer leaves it', async () => {
    const show = open('store');
    await screen.findByText(/^store: guest/);

    await show();
    expect(alive).toEqual([]);
    expect(errors).not.toHaveBeenCalled();
  });

  it('ends one app before it starts the next one', async () => {
    const show = open('store');
    await screen.findByText(/^store: guest/);

    await show('checkout');
    await screen.findByText(/^checkout: guest.*at \/checkout$/);
    expect(alive).toEqual(['checkout']);
    expect(screen.queryByText(/^store/)).not.toBeInTheDocument();
    expect(errors).not.toHaveBeenCalled();
  });

  it('gives a running app the new user and keeps its state', async () => {
    const show = open('store');
    await screen.findByText(/^store: guest/);

    signIn('jo');
    await show('store');
    await screen.findByText(/^store: jo, started as guest/);
    expect(starts).toEqual(['store']);
    expect(errors).not.toHaveBeenCalled();
  });

  it.each([0, 50, 90])(
    'starts the app once when the sign-in ends %i ms after it loads',
    async (delay) => {
      const show = open('store');
      await wait(delay);
      signIn('jo');
      await show('store');

      await screen.findByText(/^store: jo/);
      await wait(150);
      expect(starts).toEqual(['store']);
      expect(errors).not.toHaveBeenCalled();
    }
  );

  it('does not start an app that the customer left while it was loading', async () => {
    let finish: (remote: unknown) => void = () => undefined;
    jest
      .mocked(loadRemote)
      .mockReturnValue(new Promise((resolve) => (finish = resolve)));
    const show = open('store');
    await show();
    finish(createRemote('store'));

    await wait(150);
    expect(starts).toEqual([]);
    expect(errors).not.toHaveBeenCalled();
  });

  it('shows an error when the app does not load', async () => {
    jest.mocked(loadRemote).mockRejectedValue(new Error('No answer'));
    render(page('store'));
    expect(await screen.findByText(/No answer/)).toBeInTheDocument();
  });
});
