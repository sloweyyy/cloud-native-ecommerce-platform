import React, { useEffect } from 'react';
import { act } from '@testing-library/react';

import { createAppInjector } from './createAppInjector';
import type { AppInjectorProps } from './types';

const steps: string[] = [];

function App({ config }: AppInjectorProps) {
  useEffect(() => {
    steps.push('start');
    return () => {
      steps.push('end');
    };
  }, []);
  return <p>{config?.appContext?.locale}</p>;
}

const { inject, unmount } = createAppInjector(App, {
  onUnmount: () => steps.push('cleanup'),
});
const show = (locale: string) =>
  act(async () => inject('app', { config: { appContext: { locale } } }));

describe('createAppInjector', () => {
  beforeEach(() => {
    steps.length = 0;
    document.body.innerHTML = '<div id="app"></div>';
  });

  it('gives a running app the new props', async () => {
    await show('en');
    await show('vi');
    expect(document.body.textContent).toBe('vi');
    expect(steps).toEqual(['start']);
    await act(async () => unmount('app'));
  });

  it('ends the app when its element leaves the page right after', async () => {
    await show('en');
    await act(async () => {
      unmount('app');
      document.body.innerHTML = '';
    });
    expect(steps).toEqual(['start', 'end', 'cleanup']);
  });

  it('cleans up once', async () => {
    await show('en');
    await act(async () => {
      unmount('app');
      unmount('app');
    });
    expect(steps).toEqual(['start', 'end', 'cleanup']);
  });
});
