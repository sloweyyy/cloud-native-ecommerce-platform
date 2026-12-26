/**
 * Admin Module - HTTP Client Factory
 *
 * Creates Axios instances. attachAuth adds the access token and handles a 401.
 */

import axios from 'axios';
import type { AxiosInstance, InternalAxiosRequestConfig, AxiosResponse } from 'axios';
import { attachAuth } from '@ecommerce-platform/auth-provider';
import { env } from '../config';
import { ApiErrorHandler } from './api-error.handler';

export interface HttpClientOptions {
  baseURL?: string;
  timeout?: number;
  useMock?: boolean;
}

export class HttpClientFactory {
  static create(options: HttpClientOptions = {}): AxiosInstance {
    const instance = axios.create({
      baseURL: options.baseURL || env.apiBaseUrl,
      timeout: options.timeout || env.apiTimeout,
      headers: {
        'Content-Type': 'application/json',
      },
    });

    attachAuth(instance, env.apiBaseUrl);

    instance.interceptors.request.use(
      (config: InternalAxiosRequestConfig) => {
        // Handle FormData uploads - remove Content-Type header so axios can set it automatically
        // with the proper boundary (multipart/form-data; boundary=...)
        if (config.data instanceof FormData && config.headers) {
          // Delete Content-Type to let axios set it automatically with boundary
          delete config.headers['Content-Type'];
        }

        if (env.enableApiLogging) {
          console.log('[admin] 🚀 API Request:', {
            method: config.method?.toUpperCase(),
            url: config.url,
            baseURL: config.baseURL,
          });
        }

        return config;
      },
      (error) => {
        console.error('[admin] ❌ Request interceptor error:', error);
        return Promise.reject(error);
      }
    );

    instance.interceptors.response.use(
      (response: AxiosResponse) => {
        if (env.enableApiLogging) {
          console.log('[admin] ✅ API Response:', {
            url: response.config.url,
            status: response.status,
          });
        }
        return response;
      },
      (error) => {
        if (env.enableApiLogging && !axios.isCancel(error)) {
          console.error('[admin] ❌ API Error:', {
            url: error.config?.url,
            status: error.response?.status,
            message: error.message,
          });
        }
        return Promise.reject(ApiErrorHandler.handle(error));
      }
    );

    return instance;
  }

  /**
   * Create HTTP client with mock support
   */
  static createWithMock(
    options: HttpClientOptions = {},
    mockHandler?: (config: InternalAxiosRequestConfig) => Promise<AxiosResponse>
  ): AxiosInstance {
    const instance = this.create(options);

    if (env.useMockData && mockHandler) {
      instance.interceptors.request.use(
        async (config) => {
          console.warn('[admin] 🚧 Using mock data for:', config.url);
          const mockResponse = await mockHandler(config);
          throw {
            config,
            response: mockResponse,
            isAxiosError: false,
            toJSON: () => ({}),
          };
        }
      );

      instance.interceptors.response.use(
        (response) => response,
        (error) => {
          if (error.response && !error.isAxiosError) {
            return Promise.resolve(error.response);
          }
          return Promise.reject(error);
        }
      );
    }

    return instance;
  }
}

export const httpClient = HttpClientFactory.create();

export function createApiClient(
  baseURL?: string,
  options?: Omit<HttpClientOptions, 'baseURL'>
): AxiosInstance {
  return HttpClientFactory.create({ ...options, baseURL });
}
