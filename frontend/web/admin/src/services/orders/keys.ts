import {
  createCacheKeyWithScope,
  createCacheSection,
} from '../factory/createCacheKeyFactory';
import { OrdersParamsInput } from './input';

const createOrderKeys = createCacheKeyWithScope('_order');

export const ordersKeys = {
  // Without input, the key matches every page.
  all: createCacheSection((input?: OrdersParamsInput) =>
    createOrderKeys(input ? ['orders', input] : ['orders'])
  ),
  // Aligned with useGetOrderById hook
  detail: createCacheSection((id?: number) => createOrderKeys(['order', id])),
};
