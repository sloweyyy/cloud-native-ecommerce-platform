import type { ApiError } from '../http/http-client.types';
import {
  MAX_PRODUCTS,
  MAX_QUANTITY,
  MIN_QUANTITY,
} from '../services/basket/limits';

export type CheckoutProblem = {
  type: 'warning' | 'error';
  title: string;
  description: string;
  /** The cart on the screen can be old. Load it before the next try. */
  needsReload?: boolean;
  /** Add the new total to the text. */
  showTotal?: boolean;
  /** Products that nobody can buy any more. */
  unavailableIds?: string[];
};

const NOT_ORDERED = 'We did not place your order.';

const CART_CHANGED: CheckoutProblem = {
  type: 'warning',
  title: 'Your cart has changed',
  description: `${NOT_ORDERED} Check your cart and place it again.`,
  needsReload: true,
  showTotal: true,
};

/** Codes of the Basket API, for a checkout and for a change of the cart. */
function getKnownProblem(error: ApiError): CheckoutProblem | null {
  switch (error.code) {
    case 'basket-price-changed':
      return {
        type: 'warning',
        title: 'Prices in your cart have changed',
        description: `${NOT_ORDERED} Check the new prices and place it again.`,
        needsReload: true,
        showTotal: true,
      };
    case 'product-unavailable':
      return {
        type: 'warning',
        title: 'No longer available',
        description: 'Remove it from your cart to continue.',
        needsReload: true,
        unavailableIds: error.productIds ?? [],
      };
    case 'prices-not-available':
      return {
        type: 'error',
        title: "We can't check the prices right now",
        description: 'Your cart is saved. Please try again in a moment.',
      };
    case 'quantity-not-allowed':
      return {
        type: 'error',
        title: 'This quantity is not possible',
        description: `You can order from ${MIN_QUANTITY} to ${MAX_QUANTITY} of one product.`,
      };
    case 'too-many-products':
      return {
        type: 'error',
        title: 'Too many products in your cart',
        description: `You can order ${MAX_PRODUCTS} different products at once.`,
      };
    // This app found the next three itself, before it sent the order.
    case 'basket-not-loaded':
      return {
        type: 'error',
        title: "We couldn't check your cart",
        description: `${NOT_ORDERED} Please try again in a moment.`,
      };
    case 'basket-changed':
      return CART_CHANGED;
    case 'basket-empty':
      return {
        type: 'warning',
        title: 'Your cart is empty now',
        description:
          'We did not place an order from this page. If you ordered in another tab, you find the order in your order history.',
        needsReload: true,
      };
    default:
      return null;
  }
}

/** After a change of the cart that the API did not accept. */
export function getCartProblem(error: ApiError): CheckoutProblem {
  const problem = getKnownProblem(error) ?? {
    type: 'error',
    title: "We couldn't change your cart",
    description: 'Please try again in a moment.',
  };
  // The screen already shows the change, so go back to what the API has.
  return { ...problem, needsReload: true };
}

/** After a checkout that failed. */
export function getCheckoutProblem(error: ApiError): CheckoutProblem {
  const known = getKnownProblem(error);
  if (known) {
    return known;
  }
  const { statusCode } = error;
  if (statusCode === 409) {
    return CART_CHANGED;
  }
  // The gateway takes one checkout in a few seconds.
  if (statusCode === 429) {
    return {
      type: 'warning',
      title: 'Please wait a few seconds',
      description: `${NOT_ORDERED} Then place it again.`,
    };
  }
  if (statusCode && statusCode < 500) {
    return {
      type: 'error',
      title: "We couldn't place your order",
      description: error.message,
      // For example "Basket is empty", after an order from another tab.
      needsReload: statusCode === 400 && !error.errors,
    };
  }
  // The answer got lost, so the API may have accepted the order.
  return {
    type: 'error',
    title: "We don't know if your order was placed",
    description: 'Check your order history before you try again.',
    needsReload: true,
  };
}
