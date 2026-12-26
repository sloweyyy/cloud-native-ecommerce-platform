import { z } from 'zod';

import { createApiInputFactory } from '../factory/createApiInputFactory';

export const getBasketInput = createApiInputFactory(
  z.object({
    userName: z.string(),
  })
);

export const addToCartInput = createApiInputFactory(
  z.object({
    UserName: z.string().min(1, 'Username is required'),
    Items: z.array(
      z.object({
        Quantity: z.number().int().min(1),
        Price: z.number(),
        OriginalPrice: z.number(),
        DiscountAmount: z.number().default(0),
        ProductId: z.string(),
        ImageFile: z.string().optional(),
        ProductName: z.string(),
      })
    ),
  })
);

export const updateBasketItemInput = createApiInputFactory(
  z.object({
    productId: z.string(),
    quantity: z.number().int().min(0),
  })
);

export const removeBasketItemInput = createApiInputFactory(
  z.object({
    productIds: z.array(z.string()),
  })
);

/**
 * Body of POST /Basket/Checkout. The API takes the owner from the token and the
 * total from the basket. It has no limit for the last four texts, but it
 * rejects a request that leaves one of them out, so an empty state is sent.
 */
export const checkoutInput = z.object({
  firstName: z.string(),
  lastName: z.string(),
  emailAddress: z.string(),
  addressLine: z.string(),
  country: z.string(),
  state: z.string(),
  zipCode: z.string(),
  paymentMethod: z.number(),
});

export type GetBasketInput = z.infer<typeof getBasketInput>;
export type AddToCartInput = z.infer<typeof addToCartInput>;
export type UpdateBasketItemInput = z.infer<typeof updateBasketItemInput>;
export type RemoveBasketItemInput = z.infer<typeof removeBasketItemInput>;
export type CheckoutInput = z.infer<typeof checkoutInput>;

