import type { Page } from '@playwright/test';

type Watched = { what: string; from: string };
type WatchedWindow = typeof window & {
  watched: { live: () => Watched[] };
};

/**
 * Notes every React root, timer, and listener on the window or the document
 * that starts and does not end. Call it before the page opens.
 */
export async function watchPage(page: Page) {
  await page.addInitScript(() => {
    const live = new Map<unknown, Watched>();
    const note = (key: unknown, what: string) =>
      live.set(key, { what, from: new Error().stack ?? '' });

    // React reports each change of a root to this hook. An ended root is empty.
    type Root = { current: { child: unknown }; containerInfo: Element };
    Object.assign(window, {
      watched: { live: () => [...live.values()] },
      __REACT_DEVTOOLS_GLOBAL_HOOK__: {
        supportsFiber: true,
        renderers: new Map(),
        inject: () => 1,
        onCommitFiberRoot: (_: number, root: Root) => {
          if (!root.current.child) {
            live.delete(root);
          } else if (!live.has(root)) {
            note(root, `root ${root.containerInfo.id}`);
          }
        },
        onCommitFiberUnmount: () => undefined,
        onPostCommitFiberRoot: () => undefined,
        onScheduleFiberRoot: () => undefined,
        checkDCE: () => undefined,
      },
    });

    const { setTimeout, clearTimeout, setInterval, clearInterval } = window;
    const run = (handler: TimerHandler, args: unknown[]) =>
      typeof handler === 'function' && handler(...args);
    window.setTimeout = ((
      handler: TimerHandler,
      ms = 0,
      ...args: unknown[]
    ) => {
      const id = setTimeout(() => {
        live.delete(`timer ${id}`);
        run(handler, args);
      }, ms);
      note(`timer ${id}`, `timeout ${ms}`);
      return id;
    }) as typeof window.setTimeout;
    window.setInterval = ((
      handler: TimerHandler,
      ms = 0,
      ...args: unknown[]
    ) => {
      const id = setInterval(() => run(handler, args), ms);
      note(`timer ${id}`, `interval ${ms}`);
      return id;
    }) as typeof window.setInterval;
    window.clearTimeout = window.clearInterval = (id) => {
      live.delete(`timer ${id}`);
      clearTimeout(id);
      clearInterval(id);
    };

    const { addEventListener, removeEventListener } = EventTarget.prototype;
    const ids = new WeakMap<object, number>();
    let lastId = 0;
    const keyOf = (
      target: EventTarget,
      type: string,
      listener: object,
      options?: boolean | AddEventListenerOptions
    ) => {
      if (!ids.has(listener)) {
        ids.set(listener, (lastId += 1));
      }
      const capture = typeof options === 'object' ? options.capture : options;
      const name = target === document ? 'document' : 'window';
      return `${name} ${type} ${ids.get(listener)} ${Boolean(capture)}`;
    };
    EventTarget.prototype.addEventListener = function (
      type,
      listener,
      options
    ) {
      // Without "this", a call goes to the window.
      const target = this ?? window;
      const isOnce = typeof options === 'object' && options?.once;
      if ((target === window || target === document) && listener && !isOnce) {
        const key = keyOf(target, type, listener, options ?? undefined);
        if (!live.has(key)) {
          note(key, `listener ${key.split(' ', 2).join(' ')}`);
        }
      }
      return addEventListener.call(target, type, listener, options);
    };
    EventTarget.prototype.removeEventListener = function (
      type,
      listener,
      options
    ) {
      const target = this ?? window;
      if ((target === window || target === document) && listener) {
        live.delete(keyOf(target, type, listener, options ?? undefined));
      }
      return removeEventListener.call(target, type, listener, options);
    };
  });
}

/** What is still alive now, for example "listener window popstate". */
export const readLive = (page: Page) =>
  page.evaluate(() => (window as unknown as WatchedWindow).watched.live());
