import { useMemo } from 'react';
import { useGetAllProducts } from '../../services/products';
import { useGetAllOrders } from '../../services/orders';
import { useGetRecentActivities } from '../../services/activities';
import type { IconType } from '../shared/utils/iconUtils';

type StatisticItem = {
  title: string;
  value: number | string;
  iconType: IconType;
  loading: boolean;
};

type RecentActivityItem = {
  id: string;
  entityType: string;
  activityType: string;
  title: string;
  description: string;
  timeAgo: string;
};

// Shown in place of a number that did not load.
const UNKNOWN = '—';

export function useDashboardData(): {
  statistics: StatisticItem[];
  recentActivities: RecentActivityItem[];
  isLoadingActivities: boolean;
  activitiesFailed: boolean;
  hasError: boolean;
  error: unknown;
  isRetrying: boolean;
  retryFailed: () => void;
} {
  const productsQuery = useGetAllProducts({ pageIndex: 1, pageSize: 1 });
  const { data: productsData, isLoading: isLoadingProducts } = productsQuery;

  const ordersQuery = useGetAllOrders({ pageIndex: 0, pageSize: 10 });
  const { data: ordersData, isLoading: isLoadingOrders } = ordersQuery;

  const activitiesQuery = useGetRecentActivities({
    pageSize: 10,
    pageIndex: 0,
  });
  const { data: activitiesData, isLoading: isLoadingActivities } =
    activitiesQuery;

  const productsFailed = productsQuery.isError && !productsData;
  const ordersFailed = ordersQuery.isError && !ordersData;
  const activitiesFailed = activitiesQuery.isError && !activitiesData;

  function retryFailed() {
    if (productsFailed) productsQuery.refetch();
    if (ordersFailed) ordersQuery.refetch();
    if (activitiesFailed) activitiesQuery.refetch();
  }

  // An error other than a 403 comes first, because trying again can help there.
  const errors = [
    productsFailed && productsQuery.error,
    ordersFailed && ordersQuery.error,
    activitiesFailed && activitiesQuery.error,
  ].filter(Boolean) as { statusCode?: number }[];
  const error = errors.find((e) => e.statusCode !== 403) ?? errors[0];

  const totalProducts = productsData?.count || 0;
  const totalOrders = ordersData?.totalCount || 0;

  const statistics = useMemo(
    () => [
      {
        title: 'Total Products',
        value: productsFailed ? UNKNOWN : totalProducts,
        iconType: 'products' as const,
        loading: isLoadingProducts,
      },
      {
        title: 'Total Orders',
        value: ordersFailed ? UNKNOWN : totalOrders,
        iconType: 'orders' as const,
        loading: isLoadingOrders,
      },
    ],
    [
      totalProducts,
      totalOrders,
      isLoadingProducts,
      isLoadingOrders,
      productsFailed,
      ordersFailed,
    ]
  );

  const recentActivities = useMemo(() => {
    if (!activitiesData?.items || activitiesData.items.length === 0) {
      return [];
    }

    return activitiesData.items.map((activity) => ({
      id: String(activity.id),
      entityType: activity.entityType,
      activityType: activity.activityType,
      title: activity.title,
      description: activity.description || '',
      timeAgo: activity.timeAgo || 'just now',
    }));
  }, [activitiesData]);

  return {
    statistics,
    recentActivities,
    isLoadingActivities,
    activitiesFailed,
    hasError: errors.length > 0,
    error,
    isRetrying:
      (productsFailed && productsQuery.isFetching) ||
      (ordersFailed && ordersQuery.isFetching) ||
      (activitiesFailed && activitiesQuery.isFetching),
    retryFailed,
  };
}
