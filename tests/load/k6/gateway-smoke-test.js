import { check, sleep } from 'k6';
import { createTags, getEndpoint, getTestableServices } from './config.js';
import { AUTH_THRESHOLDS, currentUser, getAs, readService, signInUsers } from './auth.js';

/**
 * Gateway Smoke Test - Verify that the gateway works
 *
 * Simple test with 10 VUs for 30 seconds to verify:
 * - Gateway is accessible
 * - Endpoints are correctly mapped
 * - Sign-in works for the customer and for the admin
 * - Metrics flow to Prometheus/Grafana
 */

export let options = {
  vus: 10,
  duration: '30s',
  insecureSkipTLSVerify: true,
  thresholds: {
    ...AUTH_THRESHOLDS,
    'http_req_duration': ['p(95)<2000'],
    'http_req_failed': ['rate<0.05'],
  },
};

export function setup() {
  return signInUsers('customer', 'admin');
}

export default function (data) {
  // Test all services, and the activity list, which only an admin may read
  const services = [...getTestableServices(), 'activity'];
  const serviceName = services[Math.floor(Math.random() * services.length)];

  const response = serviceName === 'activity'
    ? getAs(currentUser(data, 'admin'), getEndpoint('ordering', 'getActivity'), {
        tags: createTags('ordering', 'smoke'),
      })
    : readService(serviceName, data, createTags(serviceName, 'smoke'));

  check(response, {
    'status is 200': (r) => r.status === 200,
    'response time < 2s': (r) => r.timings.duration < 2000,
    'no server error': (r) => r.status !== 500 && r.status !== 502 && r.status !== 503,
  });

  sleep(1);
}

export function handleSummary(data) {
  console.log('\n========================================');
  console.log('Gateway Smoke Test Results');
  console.log('========================================\n');

  const metrics = data.metrics;

  if (metrics.http_reqs) {
    console.log(`Total Requests: ${metrics.http_reqs.values.count}`);
    console.log(`Request Rate: ${metrics.http_reqs.values.rate.toFixed(2)} req/s`);
  }

  if (metrics.http_req_duration) {
    console.log(`\nResponse Times:`);
    const duration = metrics.http_req_duration.values;
    if (duration.avg) console.log(`  Average: ${duration.avg.toFixed(2)}ms`);
    if (duration.med) console.log(`  P50: ${duration.med.toFixed(2)}ms`);
    if (duration['p(95)']) console.log(`  P95: ${duration['p(95)'].toFixed(2)}ms`);
  }

  if (metrics.http_req_failed) {
    const total = metrics.http_reqs.values.count;
    const failed = metrics.http_req_failed.values.passes;
    console.log(`\nErrors:`);
    console.log(`  Total Failed: ${failed} (${(failed/total*100).toFixed(2)}%)`);
  }

  console.log('\n========================================\n');

  return {
    'stdout': '',
  };
}
