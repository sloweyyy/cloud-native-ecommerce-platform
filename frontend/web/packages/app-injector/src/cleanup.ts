import { useEffect, useRef } from 'react';

type AddListener = EventTarget['addEventListener'];

/** Notes the listeners that anybody adds to a target, until `stop`. */
function watchListeners(target: EventTarget) {
  const own = Object.getOwnPropertyDescriptor(target, 'addEventListener');
  const add = target.addEventListener;
  const added: Parameters<AddListener>[] = [];

  Object.defineProperty(target, 'addEventListener', {
    configurable: true,
    writable: true,
    value: (...args: Parameters<AddListener>) => {
      added.push(args);
      add.apply(target, args);
    },
  });

  return {
    stop: () => {
      if (own) {
        Object.defineProperty(target, 'addEventListener', own);
      } else {
        Reflect.deleteProperty(target, 'addEventListener');
      }
    },
    removeAll: () =>
      added.forEach((args) => target.removeEventListener(...args)),
  };
}

/**
 * Creates a TanStack router that can be removed again.
 *
 * With scroll restoration, a router listens to the window and the document and
 * has no way to stop. Each visit to an app creates a router, so the old ones
 * would stay in memory. This notes the listeners that a router adds while it
 * is created, and `dispose` removes them.
 */
export function createDisposableRouter<
  R extends { history: { destroy: () => void } }
>(create: () => R): { router: R; dispose: () => void } {
  const watched = [window, document].map(watchListeners);
  try {
    const router = create();
    return {
      router,
      dispose: () => {
        router.history.destroy();
        watched.forEach(({ removeAll }) => removeAll());
      },
    };
  } finally {
    watched.forEach(({ stop }) => stop());
  }
}

/** Runs `dispose` when the component ends, or when it gets another one. */
export function useDispose(dispose: () => void): void {
  const current = useRef<(() => void) | null>(null);

  useEffect(() => {
    current.current = dispose;
    return () => {
      current.current = null;
      // StrictMode ends each effect once and starts it again right away.
      queueMicrotask(() => {
        if (current.current !== dispose) {
          dispose();
        }
      });
    };
  }, [dispose]);
}

/**
 * Drops the loaded data of an app, with the timers that would drop it later.
 *
 * A save that still runs stays: the app has to know about it when the customer
 * comes back. TanStack Query drops it some time after it ends.
 */
export function clearQueryClient<
  M extends { state: { status: string } }
>(client: {
  getQueryCache: () => { clear: () => void };
  getMutationCache: () => { getAll: () => M[]; remove: (mutation: M) => void };
}): void {
  client.getQueryCache().clear();
  const mutations = client.getMutationCache();
  mutations
    .getAll()
    .filter(({ state }) => state.status !== 'pending')
    .forEach((mutation) => mutations.remove(mutation));
}
