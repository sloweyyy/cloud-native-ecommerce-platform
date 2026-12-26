import { createContext, useContext } from 'react';
import { AppInjectorProps } from '@ecommerce-platform/app-injector';

/** What the host gives to this app. Empty when the app runs on its own. */
export const HostConfigContext =
  createContext<AppInjectorProps['config']>(undefined);

export const useHostConfig = () => useContext(HostConfigContext) ?? {};
