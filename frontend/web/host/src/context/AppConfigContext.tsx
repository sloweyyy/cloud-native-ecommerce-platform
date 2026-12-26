import React, { createContext, useContext, useState, useCallback, useMemo } from 'react';
import { useNavigate } from 'react-router';
import { message } from 'antd';
import { MicroFrontendConfig, AppContext } from '@ecommerce-platform/app-injector';
import { useAuth } from '@ecommerce-platform/auth-provider';
import { authSession } from '../auth/session';

interface AppConfigContextType {
  appContext: AppContext;
  config: MicroFrontendConfig;
  updateTheme: (theme: 'light' | 'dark') => void;
}

const AppConfigContext = createContext<AppConfigContextType | undefined>(
  undefined
);

export const AppConfigProvider: React.FC<{ children: React.ReactNode }> = ({
  children,
}) => {
  const navigate = useNavigate();
  const { user, isAuthenticated, logout } = useAuth();

  const [theme, setTheme] = useState<'light' | 'dark'>(() => {
    const storedTheme = localStorage.getItem('theme');
    return storedTheme === 'dark' ? 'dark' : 'light';
  });

  const updateTheme = useCallback((newTheme: 'light' | 'dark') => {
    setTheme(newTheme);
    localStorage.setItem('theme', newTheme);
  }, []);

  const handleNavigate = useCallback(
    (path: string) => {
      try {
        navigate(path);
      } catch (error) {
        console.error('[AppConfig] Navigation error:', error);
        message.error('Navigation failed');
      }
    },
    [navigate]
  );

  const handleLogout = useCallback(async () => {
    try {
      await logout();
    } catch (error) {
      console.error('[AppConfig] Logout error:', error);
      message.error('Logout failed');
    }
  }, [logout]);

  const handleError = useCallback((error: Error) => {
    console.error('[AppConfig] Micro-frontend error:', error);
    message.error(error.message || 'An error occurred');
  }, []);

  /**
   * App context for remote modules. They read the token through authSession.
   */
  const appContext = useMemo<AppContext>(
    () => ({
      user: user && { ...user },
      isAuthenticated,
      authSession,
      theme,
      locale: 'en-US',
      basePath: '',
      apiBaseUrl: process.env.NX_API_BASE_URL || 'http://localhost:3000/api',
    }),
    [user, isAuthenticated, theme]
  );

  /**
   * Micro-frontend config with callbacks
   */
  const config = useMemo<MicroFrontendConfig>(() => ({
    appContext,
    onNavigate: handleNavigate,
    onLogout: handleLogout,
    onError: handleError,
  }), [appContext, handleNavigate, handleLogout, handleError]);

  const value = useMemo<AppConfigContextType>(() => ({
    appContext,
    config,
    updateTheme,
  }), [appContext, config, updateTheme]);

  return (
    <AppConfigContext.Provider value={value}>
      {children}
    </AppConfigContext.Provider>
  );
};

export const useAppConfig = (): AppConfigContextType => {
  const context = useContext(AppConfigContext);
  if (!context) {
    throw new Error('useAppConfig must be used within AppConfigProvider');
  }
  return context;
};
