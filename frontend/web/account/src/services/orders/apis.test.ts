import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from '../httpClient';
import { getOrders } from './apis';

const order = { id: 7, userName: 'john@example.com', totalPrice: 20.5 };
const cardFields = {
  cardName: 'John Doe',
  cardNumber: '0000000000000000',
  expiration: '12/99',
  cvv: '000',
};

describe('getOrders', () => {
  let api: MockAdapter;

  beforeEach(() => {
    api = new MockAdapter(axiosClient);
  });

  afterEach(() => {
    api.restore();
  });

  it('drops the card fields that the API can send', async () => {
    api.onGet(/Order\/john/).reply(200, [{ ...order, ...cardFields }]);
    const result = await getOrders({ params: { userName: 'john' } });

    expect(result?.data).toHaveLength(1);
    expect(result?.data[0]).toMatchObject(order);
    for (const field of Object.keys(cardFields)) {
      expect(result?.data[0]).not.toHaveProperty(field);
    }
  });

  it.each([404, 500])('fails when the API answers with %i', async (status) => {
    api.onGet(/Order\/john/).reply(status);
    await expect(
      getOrders({ params: { userName: 'john' } })
    ).rejects.toBeDefined();
  });
});
