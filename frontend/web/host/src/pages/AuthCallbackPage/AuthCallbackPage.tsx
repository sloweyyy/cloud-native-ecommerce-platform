import React from 'react';
import { Navigate, useNavigate } from 'react-router';
import { Button, Flex, Result, Spin } from 'antd';
import { useAuth } from '@ecommerce-platform/auth-provider';

import { authSession } from '../../auth/session';

/** The provider sends people here after they sign in. */
const AuthCallbackPage: React.FC = () => {
  const navigate = useNavigate();
  const { isLoading, error } = useAuth();

  if (isLoading) {
    return (
      <Flex align="center" justify="center" style={{ minHeight: '100vh' }}>
        <Spin size="large" />
      </Flex>
    );
  }

  if (error) {
    return (
      <Result
        status="error"
        title="Sign-in did not work"
        subTitle="Please try again."
        extra={[
          <Button type="primary" key="retry" onClick={() => navigate('/login')}>
            Try Again
          </Button>,
          <Button key="home" onClick={() => navigate('/')}>
            Go Home
          </Button>,
        ]}
      />
    );
  }

  return <Navigate to={authSession.getReturnPath()} replace />;
};

export default AuthCallbackPage;
