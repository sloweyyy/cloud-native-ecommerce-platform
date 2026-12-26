import React from 'react';
import { useNavigate } from 'react-router';
import { Button, Result } from 'antd';

export const NoAccess: React.FC = () => {
  const navigate = useNavigate();

  return (
    <Result
      status="403"
      title="No access"
      subTitle="Your account cannot open this page."
      extra={
        <Button type="primary" onClick={() => navigate('/')}>
          Go Home
        </Button>
      }
    />
  );
};
