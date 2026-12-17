import { Segmented } from 'antd';
import { useTranslation } from 'react-i18next';
import { changeLanguage, type Language } from '@/i18n';

/** English / العربية toggle (FR-03). Switching flips `dir="rtl"` and the Ant Design locale live. */
export function LanguageSwitch({ size = 'small' }: { size?: 'small' | 'middle' | 'large' }) {
  const { i18n, t } = useTranslation();
  const current: Language = i18n.language.startsWith('ar') ? 'ar' : 'en';

  return (
    <Segmented
      size={size}
      value={current}
      aria-label={t('common.language')}
      onChange={(value) => void changeLanguage(value as Language)}
      options={[
        { value: 'en', label: t('common.english') },
        { value: 'ar', label: t('common.arabic') },
      ]}
    />
  );
}
