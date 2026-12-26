import React, { useEffect, useMemo, useCallback, useState } from 'react';
import {
  Card,
  Typography,
  Space,
  Button,
  Popconfirm,
  Row,
  Col,
  Tooltip,
  theme,
  message,
  Tag,
} from 'antd';
import {
  ReloadOutlined,
  DeleteOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { useGetAllOrders, useDeleteOrder } from '../../services';
import type { Order } from '../../services/orders';
import { formatAddress } from '../../helpers/formatAddress';
import {
  DataTable,
  EmptyState,
  LoadError,
  SkeletonLoader,
  StatsCards,
} from '../../components/shared';

const { Title, Text } = Typography;

/**
 * Orders of all customers, newest first. The API does the paging. It has no
 * search, sorting or filter, so the page does not offer them.
 */
function OrdersManagement() {
  const [pageIndex, setPageIndex] = useState(0);
  const [pageSize, setPageSize] = useState(10);
  const [selectedRowKeys, setSelectedRowKeys] = useState<React.Key[]>([]);

  const { token } = theme.useToken();
  const { data, error, isLoading, isError, isFetching, refetch } =
    useGetAllOrders({ pageIndex, pageSize });
  const orders = data?.items ?? [];
  const totalCount = data?.totalCount ?? 0;
  const loadFailed = isError && !data;
  const { mutateAsync: deleteOrder } = useDeleteOrder();

  // The last page can disappear after a delete.
  const lastPageIndex = Math.max(0, Math.ceil(totalCount / pageSize) - 1);
  useEffect(() => {
    if (data && pageIndex > lastPageIndex) {
      setPageIndex(lastPageIndex);
    }
  }, [data, pageIndex, lastPageIndex]);

  function getOrderPlural(count: number): string {
    return count === 1 ? 'order' : 'orders';
  }

  const handleDelete = useCallback(
    async (ids: number[]) => {
      setSelectedRowKeys([]);
      const results = await Promise.allSettled(
        ids.map((id) => deleteOrder(id))
      );
      const failed = results.filter((result) => result.status === 'rejected');
      if (failed.length === 0) {
        message.success(`Deleted ${ids.length} ${getOrderPlural(ids.length)}`);
        return;
      }
      const reason = (failed[0].reason as Error)?.message ?? '';
      message.error(
        `${failed.length} of ${ids.length} ${getOrderPlural(
          ids.length
        )} not deleted. ${reason}`
      );
    },
    [deleteOrder]
  );

  function handlePageChange(page: number, nextPageSize: number) {
    // A selection on a page that is not visible could be deleted by mistake.
    setSelectedRowKeys([]);
    setPageIndex(nextPageSize === pageSize ? page - 1 : 0);
    setPageSize(nextPageSize);
  }

  // Memoized values
  const columns = useMemo(
    () => [
      {
        title: 'Order ID',
        dataIndex: 'id',
        key: 'id',
        width: '10%',
        render: (id: number) => (
          <Text strong style={{ color: token.colorPrimary }}>
            #{id}
          </Text>
        ),
      },
      {
        title: 'Customer',
        key: 'customer',
        width: '25%',
        ellipsis: true,
        render: (_: unknown, record: Order) => {
          const name = `${record.firstName || ''} ${
            record.lastName || ''
          }`.trim();
          return (
            <Space direction="vertical" size={2}>
              <Text strong>{name || record.emailAddress || '—'}</Text>
              {record.emailAddress && (
                <Text type="secondary" style={{ fontSize: token.fontSizeSM }}>
                  {record.emailAddress}
                </Text>
              )}
            </Space>
          );
        },
      },
      {
        title: 'User',
        dataIndex: 'userName',
        key: 'userName',
        width: '15%',
        ellipsis: true,
        render: (userName: string) => {
          if (userName) {
            return (
              <Tag icon={<UserOutlined />} color="blue">
                {userName}
              </Tag>
            );
          }
          return '—';
        },
      },
      {
        title: 'Delivery Address',
        key: 'address',
        width: '25%',
        render: (_: unknown, record: Order) =>
          formatAddress(record) || <Text type="secondary">Not given</Text>,
      },
      {
        title: 'Total Amount',
        dataIndex: 'totalPrice',
        key: 'totalPrice',
        width: '12%',
        align: 'right' as const,
        render: (price: number) => {
          if (price) {
            return (
              <Text strong style={{ color: token.colorSuccess }}>
                ${price.toFixed(2)}
              </Text>
            );
          }
          return <Tag>N/A</Tag>;
        },
      },
      {
        title: 'Actions',
        key: 'actions',
        width: '10%',
        fixed: 'right' as const,
        render: (_: unknown, record: Order) => (
          <Popconfirm
            title="Delete Order"
            description={
              <Space direction="vertical" size="small">
                <Text>Are you sure you want to delete order #{record.id}?</Text>
                <Text type="danger" strong>
                  This action cannot be undone.
                </Text>
              </Space>
            }
            onConfirm={() => handleDelete([record.id])}
            okText="Yes, Delete"
            cancelText="Cancel"
            okButtonProps={{ danger: true }}
          >
            <Tooltip title="Delete">
              <Button
                type="text"
                danger
                icon={<DeleteOutlined />}
                size="small"
                aria-label={`Delete order ${record.id}`}
              />
            </Tooltip>
          </Popconfirm>
        ),
      },
    ],
    [token, handleDelete]
  );

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      {/* Header Section */}
      <Row justify="space-between" align="middle">
        <Col>
          <Space direction="vertical" size={2}>
            <Title level={3} style={{ marginBottom: 0, fontWeight: 600 }}>
              Orders
            </Title>
            <Text type="secondary" style={{ fontSize: token.fontSizeSM }}>
              Orders of all customers, newest first
            </Text>
          </Space>
        </Col>
        <Col>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => refetch()}
            loading={isFetching}
          >
            Refresh
          </Button>
        </Col>
      </Row>

      {/* Statistics Cards */}
      {!loadFailed && (
        <StatsCards
          statistics={[
            {
              title: 'Total Orders',
              value: totalCount,
              iconType: 'orders',
              loading: isLoading,
            },
          ]}
          colSpan={{ xs: 24, sm: 8 }}
        />
      )}

      {selectedRowKeys.length > 0 && (
        <Card
          bodyStyle={{
            padding: token.sizeUnit * 2,
            background: token.colorPrimaryBg,
            borderRadius: token.borderRadius,
          }}
        >
          <Space>
            <Text strong>
              {selectedRowKeys.length} {getOrderPlural(selectedRowKeys.length)}{' '}
              selected
            </Text>
            <Popconfirm
              title={`Delete ${selectedRowKeys.length} ${getOrderPlural(
                selectedRowKeys.length
              )}?`}
              description="This action cannot be undone."
              onConfirm={() => handleDelete(selectedRowKeys.map(Number))}
              okText="Yes, Delete"
              cancelText="Cancel"
              okButtonProps={{ danger: true }}
            >
              <Button danger icon={<DeleteOutlined />}>
                Delete Selected
              </Button>
            </Popconfirm>
            <Button onClick={() => setSelectedRowKeys([])}>
              Clear Selection
            </Button>
          </Space>
        </Card>
      )}

      {/* Orders Table */}
      <Card bodyStyle={{ padding: 0 }}>
        {isLoading ? (
          <SkeletonLoader rows={5} />
        ) : loadFailed ? (
          <LoadError
            message="We couldn't load the orders"
            error={error}
            isRetrying={isFetching}
            onRetry={refetch}
          />
        ) : orders.length === 0 ? (
          <div style={{ padding: token.sizeUnit * 8 }}>
            <EmptyState
              title="No orders found"
              description="No orders have been placed yet"
            />
          </div>
        ) : (
          <DataTable
            columns={columns}
            dataSource={orders}
            rowKey="id"
            loading={isFetching}
            stickyHeader
            rowSelection={{
              selectedRowKeys,
              onChange: setSelectedRowKeys,
            }}
            pagination={{
              current: pageIndex + 1,
              pageSize,
              total: totalCount,
              showSizeChanger: true,
              pageSizeOptions: ['10', '20', '50', '100'],
              onChange: handlePageChange,
            }}
          />
        )}
      </Card>
    </Space>
  );
}

export default React.memo(OrdersManagement);
