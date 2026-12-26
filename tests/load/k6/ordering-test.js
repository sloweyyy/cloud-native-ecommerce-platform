import { check } from 'k6';
import { SERVICES, createTags } from './config.js';
import { AUTH_THRESHOLDS, readService, signInUsers } from './auth.js';

/**
 * Ordering Service Load Test
 * Tests the GetOrdersByUserName endpoint which retrieves orders for a specific user
 */

export let options = {
  vus: 10,  // 10 virtual users
  duration: '30s',  // Test duration
  thresholds: AUTH_THRESHOLDS,
  insecureSkipTLSVerify: true,
  tags: createTags(SERVICES.ordering.name),
};

export function setup() {
  return signInUsers('customer');
}

export default function (data) {
  const response = readService('ordering', data, createTags(SERVICES.ordering.name));

  check(response, {
    'status is 200': (r) => r.status === 200,
    'response time < 500ms': (r) => r.timings.duration < 500,
    'no server error': (r) => r.status !== 500 && r.status !== 502 && r.status !== 503,
  });
}
