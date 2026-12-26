import { useCallback } from 'react';
import { message } from 'antd';
import { useAuth } from '@ecommerce-platform/auth-provider';

/**
 * Returns a function that is true for a signed-in customer. It sends a guest to
 * the sign-in page, which leads back to the current page.
 */
export function useRequireSignIn(): () => Promise<boolean> {
  const { isAuthenticated, login } = useAuth();

  return useCallback(async () => {
    if (isAuthenticated) {
      return true;
    }
    try {
      await login();
    } catch {
      message.error("We couldn't open the sign-in page. Please try again.");
    }
    return false;
  }, [isAuthenticated, login]);
}
