import React from 'react';
import { Alert, Button } from 'antd';

type LoadErrorProps = {
  message: string;
  /** The failed request. A 403 gets its own text, because trying again does not help. */
  error?: unknown;
  isRetrying?: boolean;
  onRetry: () => void;
};

/** Shown when a request failed, so that it does not look like an empty list. */
function LoadError({ message, error, isRetrying, onRetry }: LoadErrorProps) {
  const isForbidden =
    (error as { statusCode?: number } | null | undefined)?.statusCode === 403;

  return (
    <Alert
      type="error"
      showIcon
      message={message}
      description={
        isForbidden
          ? 'Your account does not have access to this data.'
          : 'Please try again in a moment.'
      }
      action={
        !isForbidden && (
          <Button size="small" loading={isRetrying} onClick={() => onRetry()}>
            Try again
          </Button>
        )
      }
    />
  );
}

export default LoadError;
