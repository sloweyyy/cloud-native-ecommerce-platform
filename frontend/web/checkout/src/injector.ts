import '@ant-design/v5-patch-for-react-19';
import {
  clearQueryClient,
  createAppInjector,
  AppInjectorProps,
} from '@ecommerce-platform/app-injector';
import App from './App';
import { queryClient } from './services/queryClient';
import { setupMocks } from './services/mocks';

setupMocks();

const CheckoutAppInjector = createAppInjector(App, {
  onUnmount: () => clearQueryClient(queryClient),
});

export const inject = (elementId: string, props?: AppInjectorProps) => {
  CheckoutAppInjector.inject(elementId, props);
};

export const unmount = (elementId: string) => {
  CheckoutAppInjector.unmount(elementId);
};

export default {
  inject,
  unmount,
};
