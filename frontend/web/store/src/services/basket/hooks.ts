import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '@ecommerce-platform/auth-provider';
import { storeClient } from '@services/index';
import { basketKeys } from './keys';
import { withBasketLock } from './basketLock';
import type { Basket } from './schemas';
import { MAX_QUANTITY } from './limits';
import { CartNotLoadedError, QuantityLimitError } from './errors';

export const CART_UPDATED_EVENT = 'ecommerce:cart:updated';

type AddToCartPayload = {
  productId: string;
  quantity: number;
};

async function loadItems(userName: string): Promise<Basket['items']> {
  try {
    const basket = await storeClient.basket.getBasket({ params: { userName } });
    return (basket as Basket).items;
  } catch (cause) {
    throw new CartNotLoadedError({ cause });
  }
}

/** Adds to the saved basket. A save replaces it, so it has to be loaded first. */
async function addToSavedBasket(userName: string, added: AddToCartPayload) {
  const items = await loadItems(userName);
  const inCart =
    items.find(({ productId }) => productId === added.productId)?.quantity ?? 0;
  const quantity = inCart + added.quantity;
  if (quantity > MAX_QUANTITY) {
    throw new QuantityLimitError(inCart);
  }

  const lines = items.map((item) => ({
    ProductId: item.productId,
    Quantity: item.productId === added.productId ? quantity : item.quantity,
  }));
  if (inCart === 0) {
    lines.push({ ProductId: added.productId, Quantity: quantity });
  }
  return storeClient.basket.addToCart({
    payload: { UserName: userName, Items: lines },
  });
}

export function useAddToCart() {
  const queryClient = useQueryClient();
  const { user } = useAuth();

  return useMutation({
    mutationKey: ['basket-change'],
    // For browsers without locks: this still works inside this app.
    scope: { id: 'basket-change' },
    mutationFn: async (payload: AddToCartPayload) => {
      const userName = user?.sub;
      if (!userName) {
        throw new Error('User must be authenticated to add items to cart');
      }
      return withBasketLock(() => addToSavedBasket(userName, payload));
    },
    onSuccess: (data) => {
      const userName = user?.sub;
      if (!userName) {
        return;
      }

      queryClient.invalidateQueries({
        queryKey: basketKeys.getBasket.create({ userName }),
      });

      const event = new CustomEvent(CART_UPDATED_EVENT, {
        detail: {
          itemCount: data?.items?.length ?? 0,
          totalPrice: data?.totalPrice ?? 0,
          userName,
        },
      });

      window.dispatchEvent(event);
    },
  });
}
