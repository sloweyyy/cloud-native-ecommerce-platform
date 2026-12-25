import React from 'react';
import { Alert, Button } from 'antd';

type LoadErrorProps = {
  message: string;
  isRetrying?: boolean;
  onRetry: () => void;
};

/** Shown when a request failed, so that it does not look like an empty list. */
function LoadError({ message, isRetrying, onRetry }: LoadErrorProps) {
  return (
    <Alert
      type="error"
      showIcon
      message={message}
      description="Please try again in a moment."
      action={
        <Button size="small" loading={isRetrying} onClick={() => onRetry()}>
          Try again
        </Button>
      }
    />
  );
}

export default LoadError;
