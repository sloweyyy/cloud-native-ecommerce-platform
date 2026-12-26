import React, { useMemo, createContext, useContext } from 'react';
import { createRouter, RouterProvider } from '@tanstack/react-router';
import { QueryClientProvider } from '@tanstack/react-query';
import { ConfigProvider, type ThemeConfig } from 'antd';
import {
  AppInjectorProps,
  createDisposableRouter,
  useDispose,
} from '@ecommerce-platform/app-injector';
import {
  AuthProvider,
  type AuthSession,
  useAuth,
} from '@ecommerce-platform/auth-provider';
import { themeConfig as sharedThemeConfig } from '@ecommerce-platform/shared-layout';
import { routeTree } from './routeTree.gen';
import { queryClient } from './services/queryClient';
import { getBasepath } from './utils/basepath';
import { createSearchSerializer } from './utils/searchParams';

type Props = AppInjectorProps;

type RouterContextValue = {
  config?: AppInjectorProps['config'];
};

const RouterContext = createContext<RouterContextValue>({});

const searchSerializer = createSearchSerializer([]);

function InnerApp() {
  const { config } = useContext(RouterContext);
  const { user, isAuthenticated } = useAuth();
  const appContext = config?.appContext;
  const basePath = (appContext?.basePath as string) || getBasepath();

  const { router, dispose } = useMemo(
    () =>
      createDisposableRouter(() =>
        createRouter({
          routeTree,
          basepath: basePath,
          defaultPreload: 'intent',
          scrollRestoration: true,
          context: {
            queryClient,
            auth: {
              user: null,
              isAuthenticated: false,
              logout: () => undefined,
            },
            config: undefined, // Will be set by RouterProvider context prop
          },
          stringifySearch: (search) => {
            const str = searchSerializer.stringify(search);
            return str ? `?${str}` : '';
          },
          parseSearch: (searchStr) => {
            return searchSerializer.parse(searchStr);
          },
        })
      ),
    [basePath]
  );
  useDispose(dispose);

  const auth = {
    user,
    isAuthenticated,
    logout: () => undefined,
  };

  return (
    <RouterProvider
      router={router}
      context={{
        queryClient,
        auth,
        config, // FIXED: Pass config to router context
      }}
    />
  );
}

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createRouter>;
  }
}

function App(props: Props) {
  const { config } = props;
  const { appContext } = config || {};

  const authSession = appContext?.authSession as AuthSession | undefined;

  const themeConfig = sharedThemeConfig as ThemeConfig;

  return (
    <ConfigProvider theme={themeConfig}>
      <AuthProvider session={authSession}>
        <QueryClientProvider client={queryClient}>
          <RouterContext.Provider value={{ config }}>
            <InnerApp />
          </RouterContext.Provider>
        </QueryClientProvider>
      </AuthProvider>
    </ConfigProvider>
  );
}

export default App;
