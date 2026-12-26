import React from 'react';

import { Card, Space } from 'antd';

import BasketItemRow from '../BasketItemRow';
import type { BasketItem } from '../../services/basket/schemas';

type OrderSummaryCardProps = {
  items: BasketItem[];
  onUpdateQuantity: (item: BasketItem, quantity: number) => Promise<void>;
  onRemove: (productId: string) => void;
  onUnsentChange: (productId: string, isUnsent: boolean) => void;
  disabled?: boolean;
};

function OrderSummaryCard(props: OrderSummaryCardProps) {
  const { items, onUpdateQuantity, onRemove, onUnsentChange, disabled } = props;

  return (
    <Card title="Order Summary" style={{ marginBottom: 24 }}>
      <Space direction="vertical" size="middle" style={{ width: '100%' }}>
        {items.map((item: BasketItem) => (
          <BasketItemRow
            key={item.productId}
            item={item}
            onUpdateQuantity={onUpdateQuantity}
            onRemove={onRemove}
            onUnsentChange={onUnsentChange}
            disabled={disabled}
          />
        ))}
      </Space>
    </Card>
  );
}

export default React.memo(OrderSummaryCard);

