import { useQuery } from '@tanstack/react-query';
import type { AuthUser } from '@ecommerce-platform/auth-provider';
import { ReactQueryOptions } from '../types';
import * as apis from './apis';
import { orderKeys } from './keys';
import type { GetOrdersInput } from './input';

export function useGetOrders(
  input?: GetOrdersInput,
  options?: Omit<ReactQueryOptions, 'initialData'> & { user?: AuthUser | null }
) {
  const { enabled = true, user: inputUser, ...queryOptions } = options || {};
  const userName = inputUser?.sub ?? '';

  return useQuery({
    ...queryOptions,
    queryKey: orderKeys.get.create({ ...input, userName }),
    queryFn: async ({ signal }) => {
      const result = await apis.getOrders({
        params: { ...input, userName },
        options: { signal },
      });
      return result ?? null;
    },
    enabled: Boolean(enabled && userName),
    staleTime: 2 * 60 * 1000, // 2 minutes
    refetchOnMount: 'always',
    refetchOnWindowFocus: false,
  });
}
