import { z } from 'zod';
import { createApiInputFactory } from '../factory/createApiInputFactory';

// One page of all orders. The API counts pages from 0.
export const ordersParamsInput = createApiInputFactory(
  z.object({
    pageIndex: z.number().int().min(0),
    pageSize: z.number().int().min(1).max(100),
  })
);

// Input for single order by ID
export const orderByIdInput = createApiInputFactory(
  z.object({
    id: z.number(),
  })
);

// Export inferred types
export type OrdersParamsInput = z.infer<typeof ordersParamsInput>;
export type OrderByIdInput = z.infer<typeof orderByIdInput>;
