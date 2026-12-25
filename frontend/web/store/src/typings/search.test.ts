import { productListSearchSchema } from './search';

describe('productListSearchSchema', () => {
  it('does not add keys to an empty search', () => {
    const { cat, ...rest } = productListSearchSchema.parse({});
    expect(cat).toBeUndefined();
    expect(rest).toEqual({});
  });

  it('coerces the page and trims the category', () => {
    expect(
      productListSearchSchema.parse({
        page: '3',
        cat: ' lamps ',
        sort: 'priceAsc',
      })
    ).toEqual({ page: 3, cat: 'lamps', sort: 'priceAsc' });
  });

  it.each(['abc', '0', '-1', ''])('falls back to page 1 for %p', (page) => {
    expect(productListSearchSchema.parse({ page }).page).toBe(1);
  });

  it('falls back to page 1 for ?page=Infinity', () => {
    expect(productListSearchSchema.parse({ page: 'Infinity' }).page).toBe(1);
  });

  it('falls back for invalid values', () => {
    expect(
      productListSearchSchema.parse({
        brandId: 1,
        typeId: {},
        cat: '  ',
        sort: 'bad',
        filter: 'bad',
      })
    ).toEqual({ sort: 'default', filter: 'all' });
  });
});
