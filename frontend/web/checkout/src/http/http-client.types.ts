/**
 * Checkout Module - HTTP Client Types
 */

import type { AxiosError, AxiosRequestConfig, AxiosResponse } from 'axios';

export interface ApiError {
  message: string;
  statusCode?: number;
  /** Machine-readable reason, if the API sends one. */
  code?: string;
  /** The products that the error is about. */
  productIds?: string[];
  /** Messages of the API for each field. */
  errors?: Record<string, string[]>;
  originalError?: unknown;
}

export interface ApiRequestConfig extends AxiosRequestConfig {
  useMock?: boolean;
}

export interface HttpClient {
  get<T>(url: string, config?: ApiRequestConfig): Promise<T>;
  post<T>(url: string, data?: unknown, config?: ApiRequestConfig): Promise<T>;
  put<T>(url: string, data?: unknown, config?: ApiRequestConfig): Promise<T>;
  delete<T>(url: string, config?: ApiRequestConfig): Promise<T>;
  patch<T>(url: string, data?: unknown, config?: ApiRequestConfig): Promise<T>;
}

export type ApiResponse<T> = AxiosResponse<T>;
export type ApiAxiosError = AxiosError<ApiError>;

