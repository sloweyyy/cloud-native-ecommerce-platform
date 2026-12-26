import axios from 'axios';
import type { AxiosError, InternalAxiosRequestConfig } from 'axios';

import { attachAuth, connectAuthSession } from './attachAuth';
import type { AuthSession, RenewalResult } from './types';

const API = 'https://api.example/shop';

/** An API that accepts one token. It records the headers that it receives. */
function setUp(options: {
  token: string | null;
  accepts?: string | null;
  rejectsWith?: number;
  renewal?: RenewalResult;
}) {
  let { token } = options;
  const received: (string | undefined)[] = [];
  const session = {
    getAccessToken: jest.fn(async () => token),
    renew: jest.fn(async () => {
      const result = options.renewal ?? 'renewed';
      token = result === 'renewed' ? 'new' : null;
      return result;
    }),
    loginAfterRejection: jest.fn(async () => undefined),
  };
  connectAuthSession(session as unknown as AuthSession);

  const adapter = async (config: InternalAxiosRequestConfig) => {
    const header = config.headers.get('Authorization') as string | undefined;
    received.push(header ?? undefined);
    const ok =
      options.accepts === undefined || header === `Bearer ${options.accepts}`;
    const response = {
      status: ok ? 200 : options.rejectsWith ?? 401,
      statusText: '',
      headers: {},
      data: config.data,
      config,
    };
    if (!ok) {
      throw new axios.AxiosError('401', 'ERR', config, null, response);
    }
    return response;
  };
  const client = axios.create({ baseURL: API, adapter });
  attachAuth(client, API);
  return { client, session, received };
}

describe('attachAuth', () => {
  it('sends the access token to the API', async () => {
    const { client, received } = setUp({ token: 'a' });
    await client.get('/Basket');
    expect(received).toEqual(['Bearer a']);
  });

  it('sends no header for a guest', async () => {
    const { client, received } = setUp({ token: null });
    await client.get('/Catalog');
    expect(received).toEqual([undefined]);
  });

  it.each([
    'https://evil.example/shop/Basket',
    'https://api.example.evil.example/shop',
    'https://api.example@evil.example/shop',
    'http://api.example/shop/Basket',
    'https://api.example:8443/shop',
    'https://api.example/other',
    'https://api.example/shopping',
    'https://api.example/shop/../other',
    '//evil.example/shop',
  ])('never sends the token to %s', async (url) => {
    const { client, received, session } = setUp({ token: 'a' });
    await client.get(url);
    expect(received).toEqual([undefined]);
    expect(session.getAccessToken).not.toHaveBeenCalled();
  });

  it('does not renew or sign in for a 401 from another host', async () => {
    const { client, session } = setUp({ token: 'a', accepts: 'x' });
    await expect(client.get('https://other.example/')).rejects.toThrow();
    expect(session.renew).not.toHaveBeenCalled();
    expect(session.loginAfterRejection).not.toHaveBeenCalled();
  });

  it('renews once after a 401 and sends the request again', async () => {
    const { client, session, received } = setUp({ token: 'a', accepts: 'new' });
    const response = await client.post('/Basket', { id: 1 });
    expect(response.data).toEqual({ id: 1 });
    expect(received).toEqual(['Bearer a', 'Bearer new']);
    expect(session.renew).toHaveBeenCalledTimes(1);
    expect(session.renew).toHaveBeenCalledWith('a');
    expect(session.loginAfterRejection).not.toHaveBeenCalled();
  });

  it('goes to the sign-in after a second 401, without a loop', async () => {
    const { client, session, received } = setUp({ token: 'a', accepts: 'x' });
    await expect(client.get('/Basket')).rejects.toMatchObject({
      response: { status: 401 },
    });
    expect(received).toEqual(['Bearer a', 'Bearer new']);
    expect(session.renew).toHaveBeenCalledTimes(1);
    expect(session.loginAfterRejection).toHaveBeenCalledTimes(1);
  });

  it('does not renew or sign in after a 403', async () => {
    const { client, session, received } = setUp({
      token: 'a',
      accepts: 'x',
      rejectsWith: 403,
    });
    await expect(client.get('/Order')).rejects.toMatchObject({
      response: { status: 403 },
    });
    expect(received).toEqual(['Bearer a']);
    expect(session.renew).not.toHaveBeenCalled();
    expect(session.loginAfterRejection).not.toHaveBeenCalled();
  });

  it('goes to the sign-in when the session has ended', async () => {
    const { client, session, received } = setUp({
      token: 'a',
      accepts: 'x',
      renewal: 'signed-out',
    });
    await expect(client.get('/Basket')).rejects.toThrow();
    expect(received).toHaveLength(1);
    expect(session.loginAfterRejection).toHaveBeenCalledWith('/');
  });

  it('stays on the page when the provider does not answer', async () => {
    const { client, session } = setUp({
      token: 'a',
      accepts: 'x',
      renewal: 'unavailable',
    });
    await expect(client.get('/Basket')).rejects.toThrow();
    expect(session.loginAfterRejection).not.toHaveBeenCalled();
  });

  it('removes the token from results and errors, because apps log them', async () => {
    const ok = setUp({ token: 'a' });
    const response = await ok.client.get('/Basket');
    expect(JSON.stringify(response.config)).not.toContain('Bearer');

    const failed = setUp({ token: 'a', accepts: 'x' });
    const error = (await failed.client
      .get('/Basket')
      .catch((e) => e)) as AxiosError;
    expect(JSON.stringify(error)).not.toContain('Bearer');
    expect(JSON.stringify(error.response?.config)).not.toContain('Bearer');
  });
});
