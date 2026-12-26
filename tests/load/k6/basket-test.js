import { check } from 'k6';
import { SERVICES, createTags } from './config.js';
import { AUTH_THRESHOLDS, readService, signInUsers } from './auth.js';

export let options = {
  vus: 10,  // 10 virtual users
  duration: '30s',  // Test duration
  thresholds: AUTH_THRESHOLDS,
  insecureSkipTLSVerify: true,
  tags: createTags(SERVICES.basket.name),
};

export function setup() {
  return signInUsers('customer');
}

export default function (data) {
  const response = readService('basket', data, createTags(SERVICES.basket.name));

  check(response, {
    'status is 200': (r) => r.status === 200,
    'response time < 500ms': (r) => r.timings.duration < 500,
  });
}
