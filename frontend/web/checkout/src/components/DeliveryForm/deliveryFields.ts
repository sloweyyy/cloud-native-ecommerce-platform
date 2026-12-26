import type { AuthUser } from '@ecommerce-platform/auth-provider';
import type { ApiError } from '../../http/http-client.types';
import type { CheckoutInput } from '../../services/basket/input';

export type DeliveryDetails = Omit<CheckoutInput, 'paymentMethod'>;

type DeliveryField = {
  name: keyof DeliveryDetails;
  label: string;
  autoComplete: string;
  inputMode?: 'email';
  optional?: boolean;
  wide?: boolean;
};

export const DELIVERY_FIELDS: DeliveryField[] = [
  { name: 'firstName', label: 'First name', autoComplete: 'given-name' },
  { name: 'lastName', label: 'Last name', autoComplete: 'family-name' },
  {
    name: 'emailAddress',
    label: 'Email',
    autoComplete: 'email',
    inputMode: 'email',
    wide: true,
  },
  {
    name: 'addressLine',
    label: 'Address',
    autoComplete: 'street-address',
    wide: true,
  },
  { name: 'country', label: 'Country', autoComplete: 'country-name' },
  {
    name: 'state',
    label: 'State or region (optional)',
    autoComplete: 'address-level1',
    optional: true,
  },
  { name: 'zipCode', label: 'Postal code', autoComplete: 'postal-code' },
];

/** The same rule as EmailAddress() in BasketCheckoutValidator. */
export function isEmailAddress(value: string): boolean {
  const at = value.indexOf('@');
  return at > 0 && at < value.length - 1 && at === value.lastIndexOf('@');
}

export function validateField(field: DeliveryField, value = ''): string | null {
  const text = value.trim();
  if (text === '') {
    return field.optional ? null : `${field.label} is required.`;
  }
  if (field.name === 'emailAddress' && !isEmailAddress(text)) {
    return 'Email is not a valid email address.';
  }
  return null;
}

export function fromSignIn(user: AuthUser | null): Partial<DeliveryDetails> {
  return {
    firstName: user?.firstName,
    lastName: user?.lastName,
    emailAddress: user?.email,
  };
}

export function trimDetails(details: Partial<DeliveryDetails>) {
  return Object.fromEntries(
    DELIVERY_FIELDS.map(({ name }) => [name, (details[name] ?? '').trim()])
  ) as DeliveryDetails;
}

/** Splits the messages of a 400 into those of a field and all others. */
export function splitApiErrors(errors: ApiError['errors'] = {}) {
  const fields: { name: keyof DeliveryDetails; errors: string[] }[] = [];
  const others: string[] = [];
  for (const [key, messages] of Object.entries(errors)) {
    const field = DELIVERY_FIELDS.find(
      ({ name }) => name.toLowerCase() === key.toLowerCase()
    );
    if (field) {
      fields.push({ name: field.name, errors: [messages].flat() });
    } else {
      others.push(...[messages].flat());
    }
  }
  return { fields, others };
}
