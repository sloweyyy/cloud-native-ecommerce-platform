import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';
import { ReactMutationOptions } from '../types';
import { ordersKeys } from './keys';
import { OrdersParamsInput } from './input';
import * as ordersApi from './apis';
import type { OrdersPage } from './types';

/**
 * Gets one page of the orders of all customers. The page that is on the screen
 * stays there until the next one has loaded.
 */
export const useGetAllOrders = (params: OrdersParamsInput) =>
  useQuery<OrdersPage>({
    queryKey: ordersKeys.all.create(params),
    queryFn: async ({ signal }) => {
      const result = await ordersApi.getOrders({
        params,
        options: { signal },
      });
      if (!result) {
        throw new Error('The orders are missing in the answer');
      }
      return result.data;
    },
    placeholderData: keepPreviousData,
  });

/**
 * Hook to delete an order
 *
 * @param options - Mutation options (onSuccess, onError)
 * @returns Mutation object with mutate function and state
 *
 * @example
 * ```tsx
 * const deleteOrder = useDeleteOrder({
 *   onSuccess: () => {
 *     message.success('Order deleted successfully');
 *   }
 * });
 *
 * deleteOrder.mutate({ params: { id: 123 } });
 * ```
 */
export const useDeleteOrder = (
  options?: ReactMutationOptions<boolean, Error, number>
) => {
  const queryClient = useQueryClient();

  return useMutation<boolean, Error, number>({
    mutationFn: async (id: number) => {
      const result = await ordersApi.deleteOrder({ params: { id } });
      return result?.data ?? true;
    },
    onSuccess: (data, variables, context, mutation) => {
      // Invalidate relevant queries
      ordersKeys.all.invalidateQueries(queryClient);
      options?.onSuccess?.(data, variables, context, mutation);
    },
    onError: (error, variables, context, mutation) => {
      options?.onError?.(error, variables, context, mutation);
    },
  });
};
