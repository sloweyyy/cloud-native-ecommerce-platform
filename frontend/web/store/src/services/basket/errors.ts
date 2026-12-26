import { isAxiosError } from 'axios';

import { MAX_PRODUCTS, MAX_QUANTITY } from './limits';

const LIMIT_TEXT = `You can order at most ${MAX_QUANTITY} of one product.`;

export class QuantityLimitError extends Error {
  constructor(inCart: number) {
    super(`${LIMIT_TEXT} Your cart has ${inCart}.`);
  }
}

/** The saved cart is unknown, so nothing was saved over it. */
export class CartNotLoadedError extends Error {
  constructor(options: { cause: unknown }) {
    super(
      "We couldn't load your cart, so nothing was added. Please try again."
    );
    this.cause = options.cause;
  }
}

/** The text for a product that could not be added to the cart. */
export function getAddToCartError(error: unknown, productId: string): string {
  if (
    error instanceof QuantityLimitError ||
    error instanceof CartNotLoadedError
  ) {
    return error.message;
  }
  const problem = isAxiosError(error) ? error.response?.data : undefined;
  switch (problem?.code) {
    case 'product-unavailable': {
      // The API checks the whole cart, so it can be a product from before.
      const ids: unknown[] = problem.productIds ?? [];
      return ids.some(
        (id) => String(id).toLowerCase() === productId.toLowerCase()
      )
        ? 'This product is no longer available.'
        : 'A product in your cart is no longer available. Open the checkout and remove it first.';
    }
    case 'quantity-not-allowed':
      return LIMIT_TEXT;
    case 'too-many-products':
      return `Your cart can have ${MAX_PRODUCTS} different products. Remove one first.`;
    case 'prices-not-available':
      return "We can't check the prices right now. Please try again in a moment.";
    default:
      return 'Failed to add item to cart';
  }
}
