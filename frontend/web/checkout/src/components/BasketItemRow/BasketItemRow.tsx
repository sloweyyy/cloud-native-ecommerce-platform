import React, { useState, useRef, useEffect } from 'react';

import { Button, Space, Typography, InputNumber, Flex } from 'antd';
import { DeleteOutlined, PlusOutlined, MinusOutlined } from '@ant-design/icons';

import type { BasketItem } from '../../services/basket/schemas';
import { MAX_QUANTITY, MIN_QUANTITY } from '../../services/basket/limits';

const { Title, Text } = Typography;

type BasketItemRowProps = {
  item: BasketItem;
  /** Resolves after the API has answered, also when it said no. */
  onUpdateQuantity: (item: BasketItem, quantity: number) => Promise<void>;
  onRemove: (productId: string) => void;
  /** Says if the row shows a quantity that is not sent yet. */
  onUnsentChange: (productId: string, isUnsent: boolean) => void;
  disabled?: boolean;
};

function BasketItemRow(props: BasketItemRowProps) {
  const { item, onUpdateQuantity, onRemove, onUnsentChange, disabled } = props;
  const { productId, productName } = item;

  // What the customer chose, until the API has answered.
  const [draft, setDraft] = useState<number | null>(null);
  const localQuantity = draft ?? item.quantity;
  const debounceTimeoutRef = useRef<NodeJS.Timeout | null>(null);

  const isUnsent = draft !== null;
  useEffect(() => {
    onUnsentChange(productId, isUnsent);
    return () => onUnsentChange(productId, false);
  }, [productId, isUnsent, onUnsentChange]);

  useEffect(() => {
    return () => {
      if (debounceTimeoutRef.current) {
        clearTimeout(debounceTimeoutRef.current);
      }
    };
  }, []);

  function changeQuantity(value: number) {
    const quantity = Math.min(MAX_QUANTITY, Math.max(MIN_QUANTITY, value));
    if (debounceTimeoutRef.current) {
      clearTimeout(debounceTimeoutRef.current);
    }
    // Back at the saved quantity: there is nothing to send.
    if (quantity === item.quantity) {
      setDraft(null);
      return;
    }
    setDraft(quantity);
    debounceTimeoutRef.current = setTimeout(async () => {
      await onUpdateQuantity(item, quantity);
      // Keep a newer choice. A rejected one goes back to the saved quantity.
      setDraft((current) => (current === quantity ? null : current));
    }, 500);
  }

  function handleDecrease() {
    changeQuantity(localQuantity - 1);
  }

  function handleIncrease() {
    changeQuantity(localQuantity + 1);
  }

  function handleChange(value: number | null) {
    // Null is an empty field, while the customer types a new number.
    if (value !== null) {
      changeQuantity(value);
    }
  }

  function handleRemove() {
    onRemove(item.productId);
  }

  return (
    <Flex
      key={item.productId}
      gap="middle"
      justify="space-between"
      align="center"
      wrap
      style={{
        width: '100%',
        padding: '16px 0',
        borderBottom: '1px solid #f0f0f0',
      }}
    >
      <img
        src={item.imageFile || '/placeholder.png'}
        alt={item.productName}
        style={{
          width: 80,
          height: 80,
          objectFit: 'cover',
          borderRadius: 8,
        }}
      />
      <Space direction="vertical" size="small" style={{ flex: 1 }}>
        <Title level={5} style={{ margin: 0 }}>
          {item.productName}
        </Title>
        <Text type="secondary" style={{ fontSize: 12 }}>
          Qty: {localQuantity}
        </Text>
        {item.discountAmount > 0 && (
          <Space direction="vertical" size={2}>
            <Text
              delete
              type="secondary"
              style={{ fontSize: 12 }}
            >
              ${item.originalPrice.toFixed(2)} each
            </Text>
            <Text
              type="success"
              style={{ fontSize: 12, fontWeight: 600 }}
            >
              -${item.discountAmount.toFixed(2)} discount
            </Text>
            <Text
              style={{ fontSize: 13, fontWeight: 600, color: '#1890ff' }}
            >
              ${item.price.toFixed(2)} each
            </Text>
          </Space>
        )}
      </Space>
      <Space direction="vertical" align="end" size="small">
        <Space size="small">
          <Button
            size="small"
            icon={<MinusOutlined />}
            onClick={handleDecrease}
            disabled={disabled || localQuantity <= MIN_QUANTITY}
            aria-label={`Decrease quantity of ${productName}`}
          />
          <InputNumber
            size="small"
            min={MIN_QUANTITY}
            max={MAX_QUANTITY}
            precision={0}
            disabled={disabled}
            aria-label={`Quantity of ${productName}`}
            value={localQuantity}
            onChange={handleChange}
            style={{ width: 60 }}
          />
          <Button
            size="small"
            icon={<PlusOutlined />}
            onClick={handleIncrease}
            disabled={disabled || localQuantity >= MAX_QUANTITY}
            aria-label={`Increase quantity of ${productName}`}
          />
          <Button
            size="small"
            danger
            icon={<DeleteOutlined />}
            onClick={handleRemove}
            disabled={disabled}
            aria-label={`Remove ${productName}`}
          />
        </Space>
        <Text strong style={{ fontSize: 16 }}>
          ${(item.price * localQuantity).toFixed(2)}
        </Text>
      </Space>
    </Flex>
  );
}

export default React.memo(BasketItemRow);
