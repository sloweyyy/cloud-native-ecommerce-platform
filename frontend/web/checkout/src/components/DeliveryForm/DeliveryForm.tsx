import React from 'react';

import { Card, Col, Form, Input, Row } from 'antd';
import type { FormInstance } from 'antd';

import { DELIVERY_FIELDS, validateField } from './deliveryFields';
import type { DeliveryDetails } from './deliveryFields';

type DeliveryFormProps = {
  id: string;
  form: FormInstance<DeliveryDetails>;
  initialValues: Partial<DeliveryDetails>;
  disabled: boolean;
  onSubmit: (details: DeliveryDetails) => void;
};

function DeliveryForm(props: DeliveryFormProps) {
  const { id, form, initialValues, disabled, onSubmit } = props;

  return (
    <Card title="Delivery details" style={{ marginBottom: 24 }}>
      <Form
        name={id}
        form={form}
        layout="vertical"
        requiredMark={false}
        validateTrigger="onBlur"
        initialValues={initialValues}
        disabled={disabled}
        onFinish={onSubmit}
        scrollToFirstError={{ focus: true, block: 'center' }}
      >
        <Row gutter={16}>
          {DELIVERY_FIELDS.map((field) => (
            <Col key={field.name} xs={24} sm={field.wide ? 24 : 12}>
              <Form.Item
                name={field.name}
                label={field.label}
                required={!field.optional}
                rules={[
                  {
                    validator: async (_, value?: string) => {
                      const error = validateField(field, value);
                      if (error) {
                        throw new Error(error);
                      }
                    },
                  },
                ]}
              >
                <Input
                  autoComplete={field.autoComplete}
                  inputMode={field.inputMode}
                />
              </Form.Item>
            </Col>
          ))}
        </Row>
      </Form>
    </Card>
  );
}

export default React.memo(DeliveryForm);
