type Address = {
  addressLine?: string | null;
  country?: string | null;
  state?: string | null;
  zipCode?: string | null;
};

/** One line, or an empty text when the order has no address. */
export function formatAddress(order: Address): string {
  const region = [order.state, order.zipCode].filter(Boolean).join(' ');
  return [order.addressLine, region, order.country].filter(Boolean).join(', ');
}
