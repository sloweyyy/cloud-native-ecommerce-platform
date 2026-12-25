import { orderResponseSchema } from './schemas';

const item = { productId: 'p1', productName: 'Lamp', price: 10, quantity: 2 };
const order = { id: 7, userName: 'john', totalPrice: 20 };

describe('orderResponseSchema', () => {
  it('defaults missing items to an empty list and adds nothing else', () => {
    expect(orderResponseSchema.parse(order)).toEqual({ ...order, items: [] });
  });

  it('keeps null optional fields', () => {
    const input = {
      ...order,
      status: null,
      orderDate: null,
      items: [{ ...item, imageFile: null }],
    };
    expect(orderResponseSchema.parse(input)).toEqual(input);
  });

  it('rejects null items and reports the path of a bad item', () => {
    expect(
      orderResponseSchema.safeParse({ ...order, items: null }).success
    ).toBe(false);
    const result = orderResponseSchema.safeParse({
      ...order,
      items: [{ ...item, price: '10' }],
    });
    expect(result.error?.issues[0].path).toEqual(['items', 0, 'price']);
  });
});
