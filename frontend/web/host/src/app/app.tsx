import { BrowserRouter, useRoutes } from 'react-router';
import { ConfigProvider, theme } from 'antd';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AuthProvider } from '@ecommerce-platform/auth-provider';
import { authSession } from '../auth/session';
import { AppConfigProvider, useAppConfig } from '../context/AppConfigContext';
import { routes } from '../routes';
import { themeConfig } from '../config/theme';
import '../i18n/config';
import '../styles.less';

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: 1,
      refetchOnWindowFocus: false,
    },
  },
});

/**
 * Router Component that uses useRoutes hook
 */
function AppRoutes() {
  const element = useRoutes(routes);
  return element;
}

/**
 * Theme Wrapper Component
 *
 * This internal component consumes the theme from AppConfigContext
 * and applies it to the Ant Design ConfigProvider.
 * Must be rendered inside AppConfigProvider.
 */
function ThemedApp() {
  const { appContext } = useAppConfig();

  return (
    <ConfigProvider
      theme={{
        ...themeConfig,
        algorithm:
          appContext.theme === 'dark'
            ? theme.darkAlgorithm
            : theme.defaultAlgorithm,
      }}
    >
      <AppRoutes />
    </ConfigProvider>
  );
}

/**
 * Main Application Component
 *
 * This component sets up the routing and layout for the host application.
 * It wraps all micro-frontends with the AppConfigProvider to provide
 * centralized configuration and context.
 *
 * Routes are defined in routes.tsx using the refactored micro frontend architecture.
 *
 * Theme is now managed through AppConfigContext for proper state management
 * and synchronization across the application.
 *
 * Sign-in uses the OpenID Connect provider from the NX_OIDC_* settings.
 */
export function App() {
  return (
    <BrowserRouter>
      <AuthProvider session={authSession}>
        <QueryClientProvider client={queryClient}>
          <AppConfigProvider>
            <ThemedApp />
          </AppConfigProvider>
        </QueryClientProvider>
      </AuthProvider>
    </BrowserRouter>
  );
}

export default App;
