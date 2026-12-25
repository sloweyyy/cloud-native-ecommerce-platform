import { z } from 'zod';

import { createApiInputFactory } from './createApiInputFactory';
import { createApiResponseSchemaFactory } from './createApiResponseSchemaFactory';
import { createMapper } from './createMapper';
import { parseParams, parseResponse } from '../helpers/validations';

describe('createApiInputFactory', () => {
  const schema = createApiInputFactory(z.object({ id: z.string() }));

  it('keeps the own fields and the common list fields', () => {
    const input = {
      id: 'p1',
      page: 2,
      limit: 10,
      orderBy: { name: 'asc', price: 'desc' },
    };
    expect(schema.parse(input)).toEqual(input);
  });

  it('does not add keys that are missing', () => {
    expect(Object.keys(schema.parse({ id: 'p1' }))).toEqual(['id']);
  });

  it('strips unknown keys', () => {
    expect(schema.parse({ id: 'p1', other: 1 })).toEqual({ id: 'p1' });
  });

  it('rejects an unknown sort order', () => {
    const result = schema.safeParse({ id: 'p1', orderBy: { name: 'up' } });
    expect(result.success).toBe(false);
    expect(result.error?.issues[0].path).toEqual(['orderBy', 'name']);
  });
});

describe('createApiResponseSchemaFactory', () => {
  const schema = createApiResponseSchemaFactory(z.array(z.string()));
  const meta = {
    currentPage: 1,
    totalPages: 1,
    totalItems: 1,
    itemsPerPage: 10,
  };

  it('accepts data with and without meta', () => {
    expect(schema.parse({ data: ['a'] })).toEqual({ data: ['a'] });
    expect(schema.parse({ data: ['a'], meta })).toEqual({ data: ['a'], meta });
  });

  it('rejects missing data and incomplete meta', () => {
    expect(schema.safeParse({}).success).toBe(false);
    expect(schema.safeParse({ data: [], meta: {} }).success).toBe(false);
  });
});

describe('createMapper', () => {
  const mapper = createMapper<{ id: string }, string>(
    (entity) => entity.id,
    z.object({ id: z.string() })
  );
  const invalid = { id: 1 } as unknown as { id: string };

  it('maps a valid entity and returns null for null or invalid ones', () => {
    expect(mapper.toDto({ id: 'a' })).toBe('a');
    expect(mapper.toDto(null)).toBeNull();
    expect(mapper.toDto(invalid)).toBeNull();
  });

  it('skips invalid entities in a list', () => {
    expect(mapper.toListDto([{ id: 'a' }, invalid, { id: 'b' }])).toEqual([
      'a',
      'b',
    ]);
    expect(mapper.toListDto(null)).toEqual([]);
  });
});

describe('parseParams and parseResponse', () => {
  const schema = z.object({
    id: z.string().min(1, 'Id is required'),
    items: z.array(z.object({ name: z.string().min(1, 'Name is required') })),
  });
  const valid = { id: 'p1', items: [{ name: 'a' }] };

  beforeEach(() => {
    jest.spyOn(console, 'error').mockImplementation(() => undefined);
  });
  afterEach(() => jest.restoreAllMocks());

  it('returns valid data', () => {
    expect(parseParams(valid, schema)).toEqual(valid);
    expect(parseResponse(valid, schema)).toEqual(valid);
  });

  it('joins the path and message of every issue', () => {
    expect(() =>
      parseParams({ id: '', items: [{ name: '' }] }, schema)
    ).toThrow(new Error('id: Id is required; items.0.name: Name is required'));
  });

  it('returns null for an invalid response', () => {
    expect(parseResponse({ ...valid, id: '' }, schema)).toBeNull();
    expect(console.error).toHaveBeenCalledTimes(1);
  });
});
