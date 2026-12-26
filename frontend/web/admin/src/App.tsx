import React, { useMemo, createContext, useContext } from 'react';
import { createRouter, RouterProvider } from '@tanstack/react-router';
import { QueryClientProvider } from '@tanstack/react-query';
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
import { ConfigProvider, Result } from 'antd';
import { adminThemeConfig } from './config/theme';
import { routeTree } from './routeTree.gen';
import { queryClient } from './services/queryClient';
import { getBasepath } from './utils/basepath';
import { createSearchSerializer } from './utils/searchParams';

type Props = AppInjectorProps;

type RouterContextValue = {
  config?: AppInjectorProps['config'];
};

const RouterContext = createContext<RouterContextValue>({});

const searchSerializer = createSearchSerializer([
  'group',
  'service',
  'configKey',
  'env',
  'tab',
]);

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

  // This only hides the pages. The APIs have to check the role themselves.
  if (!user?.roles.includes('admin')) {
    return (
      <Result
        status="403"
        title="No access"
        subTitle="Your account cannot open this page."
      />
    );
  }

  const auth = {
    user,
    isAuthenticated,
    logout: config?.onLogout ?? (() => undefined),
  };

  return (
    <RouterProvider
      router={router}
      context={{
        queryClient,
        auth,
        config,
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
  // 1. Props destructuring
  const { config } = props;
  const { appContext } = config || {};

  const authSession = appContext?.authSession as AuthSession | undefined;

  // 2. Main render
  return (
    <ConfigProvider theme={adminThemeConfig}>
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
