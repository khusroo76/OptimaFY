import type { ThemeConfig } from 'antd';
import { fontSans, palette } from '@/theme/tokens';

/** One Ant Design theme for the whole app (FR-02). Light theme only. */
export const antdTheme: ThemeConfig = {
  token: {
    colorPrimary: palette.primary,
    colorInfo: palette.info,
    colorSuccess: palette.success,
    colorWarning: palette.warning,
    colorError: palette.danger,
    colorLink: palette.primary,
    colorBgLayout: palette.layout,
    colorBgContainer: palette.surface,
    colorBorder: palette.border,
    colorBorderSecondary: palette.borderSoft,
    colorText: palette.ink,
    colorTextHeading: palette.ink,
    colorTextSecondary: palette.inkMuted,
    borderRadius: 8,
    controlHeight: 40,
    fontFamily: fontSans,
    fontSize: 14,
  },
  components: {
    Button: {
      fontWeight: 600,
      controlHeight: 42,
      primaryShadow: 'none',
    },
    Input: {
      controlHeight: 42,
      paddingInline: 12,
    },
    Select: {
      controlHeight: 42,
    },
    Checkbox: {
      controlHeight: 22,
    },
    Card: {
      borderRadiusLG: 12,
      paddingLG: 24,
    },
    Layout: {
      headerBg: palette.surface,
      siderBg: palette.surface,
      bodyBg: palette.layout,
      headerHeight: 60,
      headerPadding: '0 24px',
    },
    Menu: {
      itemSelectedBg: palette.primarySoft,
      itemSelectedColor: palette.primary,
      itemHeight: 40,
    },
    Tag: {
      defaultBg: palette.layout,
    },
  },
};
