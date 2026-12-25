/**
 * Host Module - Environment Configuration
 */

interface EnvironmentConfig {
  apiBaseUrl: string;
  apiTimeout: number;
  oidcAuthority: string;
  oidcClientId: string;
  oidcScopes: string;
  useMockData: boolean;
  enableDiscountService: boolean;
  enableOrderTracking: boolean;
  logLevel: 'debug' | 'info' | 'warn' | 'error';
  enableApiLogging: boolean;
}

export const env: EnvironmentConfig = {
  apiBaseUrl: process.env.NX_API_BASE_URL || 'http://localhost:8010',
  apiTimeout: parseInt(process.env.NX_API_TIMEOUT || '30000', 10),
  oidcAuthority:
    process.env.NX_OIDC_AUTHORITY || 'http://localhost:8180/realms/ecommerce',
  oidcClientId: process.env.NX_OIDC_CLIENT_ID || 'ecommerce-web',
  oidcScopes: process.env.NX_OIDC_SCOPES || 'openid profile email',
  useMockData: process.env.NX_USE_MOCK_DATA === 'true',
  enableDiscountService: process.env.NX_ENABLE_DISCOUNT_SERVICE !== 'false',
  enableOrderTracking: process.env.NX_ENABLE_ORDER_TRACKING !== 'false',
  logLevel: (process.env.NX_LOG_LEVEL || 'info') as EnvironmentConfig['logLevel'],
  enableApiLogging: process.env.NX_ENABLE_API_LOGGING === 'true',
};

// Validate configuration
if (!env.apiBaseUrl) {
  throw new Error('[host] API Base URL is required');
}

if (env.useMockData) {
  console.warn('[host] 🚧 Running in MOCK DATA mode');
}

