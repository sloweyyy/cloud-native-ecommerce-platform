import { activitiesParamsInput } from './activities/input';
import { createBrandInput } from './brands/input';
import { uploadImageInput } from './catalog/input';
import { orderResponseSchema } from './orders/schemas';
import { createProductInput } from './products/input';
import { updateProductInputSchema } from './products/schemas';
import { userResponseSchema } from './user/schemas';

describe('activitiesParamsInput', () => {
  // The API applies its own paging defaults, so the request must not send any.
  it('leaves missing paging keys out', () => {
    expect(Object.keys(activitiesParamsInput.parse({}))).toEqual([]);
    expect(Object.keys(activitiesParamsInput.parse({ actor: 'john' }))).toEqual(
      ['actor']
    );
  });

  it('checks the paging limits', () => {
    expect(
      activitiesParamsInput.parse({ pageIndex: 0, pageSize: 100 })
    ).toEqual({
      pageIndex: 0,
      pageSize: 100,
    });
    for (const bad of [
      { pageIndex: -1 },
      { pageIndex: 1.5 },
      { pageSize: 0 },
      { pageSize: 101 },
    ]) {
      expect(activitiesParamsInput.safeParse(bad).success).toBe(false);
    }
  });
});

describe('userResponseSchema', () => {
  it.each(['john@example.com', "o'neil+tag@mail.example.co", null, undefined])(
    'accepts the email %p',
    (email) => {
      expect(
        userResponseSchema.safeParse({ userName: 'john', email }).success
      ).toBe(true);
    }
  );

  it.each([
    '',
    'john',
    'john@example',
    '.john@example.com',
    'a..b@example.com',
  ])('rejects the email %p', (email) => {
    expect(
      userResponseSchema.safeParse({ userName: 'john', email }).success
    ).toBe(false);
  });
});

describe('admin inputs', () => {
  it('keeps the custom messages and nested paths', () => {
    const result = createProductInput.safeParse({
      name: '',
      summary: 's',
      description: 'd',
      price: -1,
      brands: { name: '' },
      types: { name: 'Type' },
    });
    expect(
      result.error?.issues.map(({ path, message }) => [path.join('.'), message])
    ).toEqual([
      ['name', 'Product name is required'],
      ['price', 'Price must be positive'],
      ['brands.name', 'Brand name is required'],
    ]);
    expect(
      createBrandInput.safeParse({ name: '' }).error?.issues[0].message
    ).toBe('Brand name is required');
  });

  it('extends the create schema for updates', () => {
    expect(
      updateProductInputSchema.parse({ id: 'p1', name: 'Lamp', price: 0 })
    ).toEqual({
      id: 'p1',
      name: 'Lamp',
      price: 0,
    });
    expect(
      updateProductInputSchema.safeParse({ name: 'Lamp', price: 0 }).success
    ).toBe(false);
  });

  it('accepts only a File as image', () => {
    const imageFile = new File(['x'], 'x.png');
    expect(uploadImageInput.parse({ imageFile }).imageFile).toBe(imageFile);
    expect(uploadImageInput.safeParse({ imageFile: 'x.png' }).success).toBe(
      false
    );
  });
});

describe('orderResponseSchema', () => {
  it('accepts null items and adds no keys', () => {
    expect(orderResponseSchema.parse({ id: 7, items: null })).toEqual({
      id: 7,
      items: null,
    });
    expect(Object.keys(orderResponseSchema.parse({ id: 7 }))).toEqual(['id']);
  });
});
