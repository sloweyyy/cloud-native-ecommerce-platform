import { z } from 'zod';
import {
  orderResponseSchema,
  orderItemResponseSchema,
  ordersPageResponseSchema,
  orderSchema,
  orderItemSchema,
} from './schemas';

// Response types (from API)
export type OrderResponse = z.infer<typeof orderResponseSchema>;
export type OrderItemResponse = z.infer<typeof orderItemResponseSchema>;
export type OrdersPageResponse = z.infer<typeof ordersPageResponseSchema>;

// DTO types (for application use)
export type Order = z.infer<typeof orderSchema>;
export type OrderItem = z.infer<typeof orderItemSchema>;
export type OrdersPage = Omit<OrdersPageResponse, 'items'> & { items: Order[] };

// Re-export input types from input.ts
export type { OrdersParamsInput, OrderByIdInput } from './input';
