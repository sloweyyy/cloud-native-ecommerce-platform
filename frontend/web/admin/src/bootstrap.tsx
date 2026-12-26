/**
 * Admin Module - Standalone Bootstrap
 *
 * Entry point for running the admin module without the host.
 * There is no sign-in here, so everybody is a guest.
 */

import '@ant-design/v5-patch-for-react-19';
import { StrictMode } from 'react';
import * as ReactDOM from 'react-dom/client';
import { BrowserRouter } from 'react-router';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ConfigProvider, App as AntApp, message } from 'antd';
import { adminThemeConfig } from './config/theme';
import App from './App';

// Configure message to show only 1 notification at a time
message.config({
  maxCount: 1,
});

// Create a query client for standalone mode
const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 5 * 60 * 1000, // 5 minutes
      retry: 1,
      refetchOnWindowFocus: false,
    },
  },
});

/**
 * Standalone App Wrapper
 *
 * Provides necessary context providers for standalone mode.
 */
const StandaloneApp: React.FC = () => {
  return (
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <ConfigProvider
          theme={adminThemeConfig}
        >
          <AntApp>
            {/* No host config, so there is no signed-in user */}
            <App />
          </AntApp>
        </ConfigProvider>
      </BrowserRouter>
    </QueryClientProvider>
  );
};

const root = ReactDOM.createRoot(document.getElementById('root') as HTMLElement);
root.render(
  <StrictMode>
    <StandaloneApp />
  </StrictMode>
);
