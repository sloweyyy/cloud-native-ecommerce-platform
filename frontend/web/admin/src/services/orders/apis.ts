import { z } from 'zod';
import { createApiFactory } from '../factory/createApiFactory';
import { RequestParamsRequired } from '../types';
import {
  ordersParamsInput,
  OrdersParamsInput,
  orderByIdInput,
  OrderByIdInput,
} from './input';
import { orderMapper } from './mappers';
import { OrdersPage, OrdersPageResponse } from './types';
import { ordersPageResponseSchema } from './schemas';

export const apiFactory = createApiFactory('/Order', { version: 'v1' });

/** Gets one page of the orders of all customers, newest first. Admins only. */
export async function getOrders(
  request: RequestParamsRequired<OrdersParamsInput>
) {
  return apiFactory<OrdersPageResponse, OrdersPage>('GET', '/', request, {
    transformer: ({ items, ...page }) => ({
      ...page,
      items: orderMapper.toListDto(items),
    }),
    paramsSchema: ordersParamsInput,
    responseSchema: ordersPageResponseSchema,
  });
}

/**
 * Delete an order by ID
 *
 * @param request - Request with order ID
 * @param request.params.id - The order ID to delete
 * @param request.params.useMock - Use mock data for development/testing
 * @returns Success boolean
 *
 * @example
 * ```typescript
 * const result = await deleteOrder({
 *   params: { id: 123, useMock: true }
 * });
 * ```
 */
export async function deleteOrder(
  request: RequestParamsRequired<OrderByIdInput>
) {
  return apiFactory<unknown, boolean>('DELETE', `/:id`, request, {
    transformer: () => true,
    paramsSchema: orderByIdInput,
    responseSchema: z.any(),
    useMock: request?.params?.useMock ?? false,
  });
}
