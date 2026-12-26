import React, { useMemo } from 'react';
import {
  Alert,
  Typography,
  Card,
  Button,
  Table,
  Tag,
  Space,
  Skeleton,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import type { OrdersViewProps } from '../types';
import type { Order } from '../../services/orders';
import { formatAddress } from '../../helpers/formatAddress';

const { Title, Text } = Typography;

const STATUS_COLORS: Record<string, string> = {
  delivered: 'green',
  shipped: 'blue',
  processing: 'orange',
  pending: 'yellow',
  cancelled: 'red',
};

function OrdersView(props: OrdersViewProps) {
  const { orders, isLoading, isError, isRetrying, onRetry } = props;

  const columns = useMemo<ColumnsType<Order>>(
    () => [
      {
        title: 'Order ID',
        dataIndex: 'id',
        key: 'id',
        render: (id: number) => <Text strong>#{id}</Text>,
      },
      {
        title: 'Date',
        dataIndex: 'orderDate',
        key: 'orderDate',
        render: (date: string) => {
          if (!date) {
            return 'N/A';
          }
          try {
            return new Date(date).toLocaleDateString();
          } catch {
            return date;
          }
        },
      },
      {
        title: 'Items',
        dataIndex: 'totalItems',
        key: 'totalItems',
        render: (items: number | undefined) => items ?? 'N/A',
      },
      {
        title: 'Total',
        dataIndex: 'totalPrice',
        key: 'totalPrice',
        render: (total: number | null) =>
          total === null ? 'N/A' : `$${total.toFixed(2)}`,
      },
      {
        title: 'Deliver to',
        key: 'deliverTo',
        render: (_: unknown, order: Order) => {
          const name = [order.firstName, order.lastName]
            .filter(Boolean)
            .join(' ');
          const address = formatAddress(order);
          if (!name && !address) {
            return 'N/A';
          }
          return (
            <Space direction="vertical" size={0} style={{ minWidth: 160 }}>
              {name && <Text>{name}</Text>}
              {address && <Text type="secondary">{address}</Text>}
            </Space>
          );
        },
      },
      {
        title: 'Status',
        dataIndex: 'status',
        key: 'status',
        render: (status: string | null | undefined) => {
          if (!status) {
            return 'N/A';
          }
          const normalizedStatus = status.toLowerCase();
          return (
            <Tag color={STATUS_COLORS[normalizedStatus] || 'default'}>
              {normalizedStatus.toUpperCase()}
            </Tag>
          );
        },
      },
    ],
    []
  );

  // The API sends the oldest order first.
  const newestFirst = useMemo(
    () => [...orders].sort((a, b) => b.id - a.id),
    [orders]
  );

  // Early return for loading state
  if (isLoading) {
    return (
      <Card>
        <Space direction="vertical" size="large" style={{ width: '100%' }}>
          <Title level={3}>Order History</Title>
          <Skeleton active />
          <Skeleton active />
          <Skeleton active />
        </Space>
      </Card>
    );
  }

  if (isError && orders.length === 0) {
    return (
      <Alert
        type="error"
        showIcon
        message="We couldn't load your orders"
        description="Please try again in a moment."
        action={
          <Button size="small" loading={isRetrying} onClick={() => onRetry?.()}>
            Try again
          </Button>
        }
      />
    );
  }

  return (
    <Card>
      <Space direction="vertical" size="middle" style={{ width: '100%' }}>
        <Title level={3}>Order History</Title>
        <Table
          dataSource={newestFirst}
          columns={columns}
          rowKey="id"
          scroll={{ x: true }}
          pagination={{ pageSize: 10 }}
          locale={{
            emptyText: 'No orders found',
          }}
        />
      </Space>
    </Card>
  );
}

export default React.memo(OrdersView);
