import { z } from 'zod';

export const orderItemResponseSchema = z.object({
  productId: z.string(),
  productName: z.string(),
  price: z.number(),
  quantity: z.number(),
  imageFile: z.string().optional().nullable(),
});

// The API can also send card fields. They are left out, so zod drops them.
export const orderResponseSchema = z.object({
  id: z.number(),
  userName: z.string().optional().nullable(),
  totalPrice: z.number().optional().nullable(),
  firstName: z.string().optional().nullable(),
  lastName: z.string().optional().nullable(),
  emailAddress: z.string().optional().nullable(),
  addressLine: z.string().optional().nullable(),
  country: z.string().optional().nullable(),
  state: z.string().optional().nullable(),
  zipCode: z.string().optional().nullable(),
  paymentMethod: z.number().optional().nullable(),
  orderDate: z.string().optional().nullable(),
  status: z.string().optional().nullable(),
  items: z.array(orderItemResponseSchema).optional().nullable(),
});

export const ordersPageResponseSchema = z.object({
  items: z.array(orderResponseSchema),
  totalCount: z.number(),
  pageIndex: z.number(),
  pageSize: z.number(),
  totalPages: z.number(),
});

export const orderItemSchema = z.object({
  productId: z.string(),
  productName: z.string(),
  price: z.number(),
  quantity: z.number(),
  imageFile: z.string().optional().nullable(),
  itemTotal: z.number().optional(),
});

export const orderSchema = z.object({
  id: z.number(),
  userName: z.string().optional().nullable(),
  totalPrice: z.number().optional().nullable(),
  orderDate: z.string().optional().nullable(),
  status: z.string().optional().nullable(),
  items: z.array(orderItemSchema).optional(),
  totalItems: z.number().optional(),
  firstName: z.string().optional().nullable(),
  lastName: z.string().optional().nullable(),
  emailAddress: z.string().optional().nullable(),
  addressLine: z.string().optional().nullable(),
  country: z.string().optional().nullable(),
  state: z.string().optional().nullable(),
  zipCode: z.string().optional().nullable(),
});
