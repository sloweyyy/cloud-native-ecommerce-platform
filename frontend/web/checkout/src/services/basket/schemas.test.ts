import { basketMapper } from './mappers';
import { addToCartInput, getBasketInput } from './input';
import { basketResponseSchema } from './schemas';

const item = { productId: 'p1', productName: 'Lamp', price: 10, quantity: 2 };

describe('basket schemas', () => {
  it('fills the defaults of a basket response', () => {
    expect(basketResponseSchema.parse({ userName: 'john' })).toEqual({
      userName: 'john',
      items: [],
    });
    expect(
      basketResponseSchema.parse({ userName: 'john', items: [item] }).items[0]
    ).toEqual({ ...item, originalPrice: 0, discountAmount: 0 });
  });

  it('accepts a null image and rejects a null price', () => {
    const parse = (extra: object) =>
      basketResponseSchema.safeParse({
        userName: 'john',
        items: [{ ...item, ...extra }],
      });
    expect(parse({ imageFile: null }).success).toBe(true);
    expect(parse({ price: null }).error?.issues[0].path).toEqual([
      'items',
      0,
      'price',
    ]);
  });

  it('maps a response without totals', () => {
    expect(
      basketMapper.toDto(
        basketResponseSchema.parse({ userName: 'john', items: [item] })
      )
    ).toMatchObject({
      totalPrice: 20,
      itemCount: 1,
      isEmpty: false,
    });
  });
});

describe('basket inputs', () => {
  it('requires a user name', () => {
    expect(getBasketInput.safeParse({}).success).toBe(false);
    expect(getBasketInput.parse({ userName: 'john' })).toEqual({
      userName: 'john',
    });
  });

  it('fills the discount and keeps the custom message', () => {
    const line = {
      Quantity: 1,
      Price: 5,
      OriginalPrice: 5,
      ProductId: 'p1',
      ProductName: 'Lamp',
    };
    expect(
      addToCartInput.parse({ UserName: 'john', Items: [line] }).Items[0]
    ).toEqual({
      ...line,
      DiscountAmount: 0,
    });
    const result = addToCartInput.safeParse({
      UserName: '',
      Items: [{ ...line, Quantity: 1.5 }],
    });
    expect(result.error?.issues.map((issue) => issue.path)).toEqual([
      ['UserName'],
      ['Items', 0, 'Quantity'],
    ]);
    expect(result.error?.issues[0].message).toBe('Username is required');
  });
});
