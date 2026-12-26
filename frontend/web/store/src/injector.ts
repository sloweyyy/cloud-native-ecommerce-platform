import '@ant-design/v5-patch-for-react-19';
import {
  clearQueryClient,
  createAppInjector,
  AppInjectorProps,
} from '@ecommerce-platform/app-injector';
import App from './App';
import { queryClient } from './services/queryClient';
import './services/mocks';

const StoreAppInjector = createAppInjector(App, {
  onUnmount: () => clearQueryClient(queryClient),
});

export const inject = (elementId: string, props?: AppInjectorProps) => {
  StoreAppInjector.inject(elementId, props);
};

export const unmount = (elementId: string) => {
  StoreAppInjector.unmount(elementId);
};

export default {
  inject,
  unmount,
};
