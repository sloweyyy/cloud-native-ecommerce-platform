import {
  useIsMutating,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';
import { useAuth } from '@ecommerce-platform/auth-provider';
import { checkoutClient } from '../index';
import {
  UpdateBasketItemInput,
  RemoveBasketItemInput,
  CheckoutInput,
} from './input';
import { basketKeys } from './keys';
import { isSameProduct } from './apis';
import { withBasketLock } from './basketLock';
import type { Basket, BasketItem } from './schemas';

export const CART_UPDATED_EVENT = 'ecommerce:cart:updated';
const BASKET_CHANGE_KEY = ['basket-change'];

function updateBasketCache(
  queryClient: ReturnType<typeof useQueryClient>,
  newBasketData: Basket | null,
  userName: string
) {
  if (newBasketData) {
    queryClient.setQueryData(basketKeys.getBasket.create({ userName }), {
      data: newBasketData,
    });
  } else {
    queryClient.invalidateQueries({
      queryKey: basketKeys.getBasket.create({ userName }),
    });
  }

  window.dispatchEvent(new CustomEvent(CART_UPDATED_EVENT));
}

export function useGetBasket() {
  const { user } = useAuth();
  const userName = user?.sub;

  return useQuery<{ data: Basket } | null>({
    queryKey: basketKeys.getBasket.create({ userName: userName ?? '' }),
    queryFn: async ({ signal }) => {
      if (!userName) {
        throw new Error('User must be authenticated to access basket');
      }
      // Waits for a save that is still running, for example in the store.
      const response = await withBasketLock(
        () =>
          checkoutClient.basket.getBasket({
            params: { userName },
            options: { signal },
          }),
        'shared'
      );
      const basketData = response as Basket | undefined;
      return basketData ? { data: basketData } : null;
    },
    enabled: !!userName,
    staleTime: 30 * 1000,
    refetchOnMount: false,
    refetchOnWindowFocus: false,
  });
}

/** True while a new quantity or a removal is on its way to the API. */
export function useIsBasketChanging() {
  return useIsMutating({ mutationKey: BASKET_CHANGE_KEY }) > 0;
}

export function useUpdateBasketItem() {
  const queryClient = useQueryClient();
  const { user } = useAuth();

  return useMutation({
    mutationKey: BASKET_CHANGE_KEY,
    // Each change saves the whole basket, so they must run one after another.
    scope: { id: BASKET_CHANGE_KEY[0] },
    mutationFn: async (input: UpdateBasketItemInput) => {
      const userName = user?.sub;
      if (!userName) {
        throw new Error('User must be authenticated to update basket');
      }
      return withBasketLock(() =>
        checkoutClient.basket.updateBasketItem({
          payload: { ...input, userName },
        })
      );
    },
    onMutate: async (input) => {
      const userName = user?.sub;
      if (!userName) {
        return { previousBasket: null };
      }
      const basketKey = basketKeys.getBasket.create({ userName });
      await queryClient.cancelQueries({ queryKey: basketKey });

      const previousBasket = queryClient.getQueryData<{ data: Basket } | null>(
        basketKey
      );

      if (previousBasket?.data) {
        const updatedItems = previousBasket.data.items.map((item) =>
          item.productId === input.productId
            ? { ...item, quantity: input.quantity }
            : item
        );

        const updatedBasket: Basket = {
          ...previousBasket.data,
          items: updatedItems,
          totalPrice: updatedItems.reduce(
            (sum, item) => sum + item.price * item.quantity,
            0
          ),
          itemCount: updatedItems.length,
          isEmpty: updatedItems.length === 0,
        };

        queryClient.setQueryData(basketKey, { data: updatedBasket });
      }

      return { previousBasket };
    },
    onError: (err, input, context) => {
      const userName = user?.sub;
      if (!userName || !context?.previousBasket) {
        return;
      }
      const basketKey = basketKeys.getBasket.create({ userName });
      queryClient.setQueryData(basketKey, context.previousBasket);
    },
    onSettled: (response, error, input) => {
      // Sync cache with server response after mutation completes (success or error)
      // Only update if mutation succeeded and data is different from optimistic update
      if (!error && response) {
        const responseData = response as { data: Basket } | null;
        const data = responseData?.data ?? null;
        if (data) {
          const userName = user?.sub;
          if (!userName) {
            return;
          }
          const basketKey = basketKeys.getBasket.create({ userName });
          const currentCache = queryClient.getQueryData<{
            data: Basket;
          } | null>(basketKey);

          // Only update if data is actually different from optimistic update
          if (
            !currentCache?.data ||
            JSON.stringify(currentCache.data.items) !==
              JSON.stringify(data.items)
          ) {
            queryClient.setQueryData(basketKey, { data });
          }
        }
      }
    },
  });
}

export function useRemoveBasketItem() {
  const queryClient = useQueryClient();
  const { user } = useAuth();

  return useMutation({
    mutationKey: BASKET_CHANGE_KEY,
    // Each change saves the whole basket, so they must run one after another.
    scope: { id: BASKET_CHANGE_KEY[0] },
    mutationFn: async (input: RemoveBasketItemInput) => {
      const userName = user?.sub;
      if (!userName) {
        throw new Error(
          'User must be authenticated to remove items from basket'
        );
      }
      return withBasketLock(() =>
        checkoutClient.basket.removeBasketItems({
          payload: { ...input, userName },
        })
      );
    },
    onMutate: async (input) => {
      const userName = user?.sub;
      if (!userName) {
        return { previousBasket: null };
      }
      const basketKey = basketKeys.getBasket.create({ userName });
      await queryClient.cancelQueries({ queryKey: basketKey });

      const previousBasket = queryClient.getQueryData<{ data: Basket } | null>(
        basketKey
      );

      if (previousBasket?.data) {
        const updatedItems = previousBasket.data.items.filter(
          (item) =>
            !input.productIds.some((id) => isSameProduct(id, item.productId))
        );

        const updatedBasket: Basket = {
          ...previousBasket.data,
          items: updatedItems,
          totalPrice: updatedItems.reduce(
            (sum, item) => sum + item.price * item.quantity,
            0
          ),
          itemCount: updatedItems.length,
          isEmpty: updatedItems.length === 0,
        };

        queryClient.setQueryData(basketKey, { data: updatedBasket });
      }

      return { previousBasket };
    },
    onError: (err, input, context) => {
      const userName = user?.sub;
      if (!userName || !context?.previousBasket) {
        return;
      }
      const basketKey = basketKeys.getBasket.create({ userName });
      queryClient.setQueryData(basketKey, context.previousBasket);
    },
    onSettled: (response, error, input) => {
      // Sync cache with server response after mutation completes (success or error)
      // Only update if mutation succeeded and data is different from optimistic update
      if (!error && response) {
        const responseData = response as { data: Basket } | null;
        const data = responseData?.data ?? null;
        if (data) {
          const userName = user?.sub;
          if (!userName) {
            return;
          }
          const basketKey = basketKeys.getBasket.create({ userName });
          const currentCache = queryClient.getQueryData<{
            data: Basket;
          } | null>(basketKey);

          // Only update if data is actually different from optimistic update
          if (
            !currentCache?.data ||
            JSON.stringify(currentCache.data.items) !==
              JSON.stringify(data.items)
          ) {
            queryClient.setQueryData(basketKey, { data });
          }
        }
      }
    },
  });
}

export function useCheckout() {
  const queryClient = useQueryClient();
  const { user } = useAuth();

  return useMutation({
    mutationFn: async ({
      seenItems,
      ...payload
    }: CheckoutInput & { seenItems: BasketItem[] }) => {
      const userName = user?.sub;
      if (!userName) {
        throw new Error('User must be authenticated to checkout');
      }
      return withBasketLock(() =>
        checkoutClient.basket.checkout({ payload, userName, seenItems })
      );
    },
    onSuccess: () => {
      const userName = user?.sub;
      if (!userName) {
        return;
      }
      const emptyBasket: Basket = {
        userName,
        items: [],
        totalPrice: 0,
        itemCount: 0,
        isEmpty: true,
      };
      updateBasketCache(queryClient, emptyBasket, userName);
    },
  });
}
