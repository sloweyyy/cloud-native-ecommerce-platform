import { z } from 'zod';

import { createApiInputFactory } from '../factory/createApiInputFactory';

export const getOrdersInput = createApiInputFactory(
  z.object({
    userName: z.string().min(1),
    useMock: z.boolean().optional(),
  })
);

export type GetOrdersInput = z.infer<typeof getOrdersInput>;
