import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';

import CartPreview from './CartPreview';

const EMPTY = 'Your cart is empty';
const LOAD_FAILED = "We couldn't load your cart";

describe('CartPreview', () => {
  it('shows an error with a retry when the cart did not load', () => {
    const onRetry = jest.fn();
    render(
      <MemoryRouter>
        <CartPreview visible items={[]} isError onRetry={onRetry} />
      </MemoryRouter>
    );

    expect(screen.getByText(LOAD_FAILED)).toBeInTheDocument();
    expect(screen.queryByText(EMPTY)).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it('shows the empty text for an empty cart', () => {
    render(
      <MemoryRouter>
        <CartPreview visible items={[]} />
      </MemoryRouter>
    );

    expect(screen.getByText(EMPTY)).toBeInTheDocument();
  });
});
