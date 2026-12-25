import axios, {
  AxiosError,
  AxiosInstance,
  AxiosRequestTransformer,
  AxiosResponse,
  AxiosResponseTransformer,
} from 'axios';

import { attachAuth } from '@ecommerce-platform/auth-provider';

import { env } from '../config';
import { emitter, EVENT_NAMES } from '@libs/TinyEmitter';
import { HttpError } from './types';

function createAxiosClientWithAuth(
  baseURL: string,
  timeout = 60 * 1000
): AxiosInstance {
  const client = axios.create({
    baseURL,
    timeout,
  });
  attachAuth(client, env.apiBaseUrl);
  return client;
}

const axiosClient = createAxiosClientWithAuth(env.apiBaseUrl, env.apiTimeout);

function addResponseInterceptors(client: AxiosInstance) {
  client.interceptors.response.use(
    function (response: AxiosResponse) {
      return response;
    },
    function (error: AxiosError) {
      const { status, statusText, data } = error.response || {};
      if (status && [401, 403].includes(status)) {
        const httpError = new HttpError(
          status,
          statusText || '',
          error?.message || 'Something went wrong',
          data
        );

        emitter.emit(EVENT_NAMES.API_ERROR_WITH_STATUS, httpError);

        return Promise.reject(httpError);
      }

      if (!axios.isCancel(error)) {
        const errorMessage =
          (error as AxiosError)?.message || 'Network error occurred';
        emitter.emit(EVENT_NAMES.API_ERROR, errorMessage);
      }

      return Promise.reject(error);
    }
  );
}

addResponseInterceptors(axiosClient);

const transformRequestDefaults = axiosClient.defaults
  .transformRequest as AxiosRequestTransformer[];
const transformResponseDefaults = axiosClient.defaults
  .transformResponse as AxiosResponseTransformer[];

export {
  axiosClient,
  createAxiosClientWithAuth,
  transformRequestDefaults,
  transformResponseDefaults,
};
