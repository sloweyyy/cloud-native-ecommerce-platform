module.exports = {
  displayName: 'checkout',
  preset: '../jest.preset.js',
  setupFiles: ['@ant-design/v5-patch-for-react-19'],
  transform: {
    '^(?!.*\\.(js|jsx|ts|tsx|css|json)$)': '@nx/react/plugins/jest',
    '^.+\\.[tj]sx?$': ['babel-jest', { presets: ['@nx/react/babel'] }],
  },
  moduleFileExtensions: ['ts', 'tsx', 'js', 'jsx'],
  coverageDirectory: '../coverage/checkout',
};
