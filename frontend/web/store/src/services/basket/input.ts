import { z } from 'zod';

import { createApiInputFactory } from '../factory/createApiInputFactory';

export const getBasketInput = createApiInputFactory(
  z.object({
    userName: z.string(),
  })
);

/** The API takes names and prices from the catalog, and not from here. */
export const addToCartInput = createApiInputFactory(
  z.object({
    UserName: z.string().min(1, 'Username is required'),
    Items: z.array(
      z.object({
        Quantity: z.number().int().min(1),
        ProductId: z.string(),
      })
    ),
  })
);

export type GetBasketInput = z.infer<typeof getBasketInput>;
export type AddToCartInput = z.infer<typeof addToCartInput>;
