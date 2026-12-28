# خطة 4 — نقطة 3: ETA فعلي (فاتورة إلكترونية مصرية)

تاريخ البحث والتنفيذ: 2026-12-28. لا إرسال فعلي حدث، ولا
بيانات حقيقية استُخدمت، ولا أسرار في الكود أو هذا الملف.
الاختبار كله ضد fake handler محلي.

## ما وُجد أصلًا قبل هذه النقطة

- `EtaInvoiceAdapter`: مسودة غير موقعة (`IsSigned=false`)
  وغير مرسلة.
- مهمة 69: `EtaGateway`/`EtaHttpGateway` (إرسال/حالة/إلغاء/
  رفض)، `EtaSubmissionService` (تنسيق وعدم تكرار)،
  `EtaCadesBesSigner` + محاكاة، `EtaCanonicalSerializer`،
  سجل إشعارات دائنة بسقف، ومحاكاة خادم وهمي 33/33 سابقة.
- هذه النقطة أضافت ملفات جديدة فقط ولم تعدّل الموجود:
  `EtaOfficialCanonical.cs`، `EtaActualSigner.cs`،
  `EtaActualClient.cs`، واختباراتها
  `SimpleAccountingAppNew.Tests/Plan4EtaActualClientTests.cs`.

## البحث الرسمي (ETA SDK)

المصدر الأساسي SDK المنظومة الرسمي
`sdk.invoicing.eta.gov.eg` (بوابة الفاتورة)، وقورن بـOdoo
وSAP أدناه.

### البيئات والعناوين

| | ما قبل الإنتاج (preprod) | الإنتاج |
|---|---|---|
| الهوية | `https://id.preprod.eta.gov.eg/connect/token` | `https://id.eta.gov.eg/connect/token` |
| API | `https://api.preprod.invoicing.eta.gov.eg` | `https://api.invoicing.eta.gov.eg` |
| البوابة | `https://preprod.invoicing.eta.gov.eg` | `https://invoicing.eta.gov.eg` |

اعتماد ERP منفصل لكل بيئة؛ اعتماد بيئة لا يعمل على الأخرى.
المصدر الرسمي لعناوين preprod/prod في إعدادات Toolkit:
`https://sdk.invoicing.eta.gov.eg/toolkit/static-config/`
و`https://sdk.invoicing.eta.gov.eg/toolkit/config/`.

### OAuth

`POST /connect/token` على خدمة الهوية (لا خدمة API)،
OAuth 2.0 client credentials: ترويسة
`Authorization: Basic base64(client_id:client_secret)`،
وجسم `grant_type=client_credentials` و`scope=InvoicingAPI`
(اختياري)، وترويسة `onbehalfof` برقم التسجيل عند الدخول
كوسيط. الرد `access_token` Bearer و`expires_in` (3600
ثانية = ساعة)؛ النظام مسؤول عن التجديد قبل الانتهاء.
المصدر:
`https://sdk.invoicing.eta.gov.eg/api/01-login-as-taxpayer-system/`

> فرق عن الموجود: `EtaHttpGateway` الأقدم يرسل
> client_id/client_secret في جسم النموذج؛ الرسمي لERP هو
> Basic في الترويسة. العميل الجديد يطبق الرسمي، وتوحيد
> القديم عليه أو إيقافه خطوة لاحقة خارج ملكية هذه النقطة.

### الإرسال والحالة

- إرسال: `POST /api/v1.0/documentsubmissions` بجسم
  `{"documents":[...]}` JSON أو XML؛ الرد 202 لأن التحقق
  غير مكتمل، وفيه `submissionUUID` و`acceptedDocuments`
  (uuid/longId/internalId) و`rejectedDocuments`
  (internalId/error). القبول دخول تحقق، لا صحة نهائية.
  أخطاء موثقة: `BadStructure`، `MaximumSizeExceeded`
  (قسّم الدفعة)، `IncorrectSubmitter`، `Forbidden`،
  و`DuplicateSubmission` 422 عند إرسال مطابق خلال آخر
  10 دقائق مع `Retry-After`.
  المصدر:
  `https://sdk.invoicing.eta.gov.eg/einvoicingapi/01-submit-documents/`
- حالة دفعة: `GET /api/v1.0/documentsubmissions/{uuid}`
  مع `pageNo/pageSize`؛ `overallStatus`:
  in progress/valid/partially valid/invalid، وملخص كل
  مستند بحالته submitted/valid/invalid/rejected/cancelled.
  المصدر:
  `https://sdk.invoicing.eta.gov.eg/einvoicingapi/09-get-submission/`
- حالة مستند: `GET /api/v1.0/documents/{uuid}/details`
  مع `validationResults` (In progress/Valid/Invalid
  وخطوات التحقق). المصدر:
  `https://sdk.invoicing.eta.gov.eg/einvoicingapi/11-get-document-details/`
- `internalId` رقم ERP الداخلي ويرجع في الرد للربط؛
  `uuid` معرّف المنظومة (26 حرفًا) و`longId` للاستعلام
  المجهول/المطبوع. أنواع المستندات في جداول SDK:
  i/c/d/ii/ei/ec/ed وإصدار 1.0. المصادر:
  `https://sdk.invoicing.eta.gov.eg/documents/invoice-v1-0/`
  و`https://sdk.invoicing.eta.gov.eg/documents/credit-note-v1-0/`

> ملحوظة أسماء JSON: جداول SDK نفسها تنبّه أن تسمية
> الخصائص قد تختلف بين JSON وXML، والباني القائم يستخدم
> `internalID` و`documentType:"I"/"C"` و
> `signatures[].signatureType`. العميل الجديد يقبل
> الصيغتين عند القراءة ولا يغيّر الحمولة الموقعة، لكن
> تأكيد الاسم الفعلي يكون بعينة Postman الرسمية على
> preprod قبل الإنتاج — لا يُدّعى حسمه هنا.

### الإلغاء والرفض والاعتراض والإشعار الدائن

- إلغاء المصدّر ورفض المستقبِل:
  `PUT /api/v1.0/documents/state/{uuid}/state` بجسم
  `{"status":"cancelled"|"rejected","reason":"..."}`،
  داخل مهلة خاصة بنوع المستند تُقرأ من workflow
  parameters في Get Document Type (قيمة مضبوطة من ETA
  وفق القانون، لا رقم ثابت في الكود). بعد المهلة
  التصحيح بإشعار دائن. أخطاء: `OperationPeriodOver`،
  `IncorrectState`، `ActiveReferencingDocuments`،
  تجميد، `Forbidden`. المصادر:
  `https://sdk.invoicing.eta.gov.eg/einvoicingapi/02-cancel-document/`
  و`https://sdk.invoicing.eta.gov.eg/einvoicingapi/03-reject-document/`
- اعتراض المستقبِل على الإلغاء:
  `PUT .../documents/state/{uuid}/decline/cancelation`
  (إملاء cancelation كما في الرسمي)، واعتراض المصدّر
  على الرفض: `PUT .../decline/rejection`؛ مرة واحدة
  وداخل مهلة النوع. المصادر:
  `https://sdk.invoicing.eta.gov.eg/einvoicingapi/12-decline-cancellation/`
  و`https://sdk.invoicing.eta.gov.eg/einvoicingapi/13-decline-rejection/`
- إشعار دائن نوع c (وec للتصدير)، `references` تحمل
  UUIDs الفواتير السابقة، والمبالغ لا تتجاوز المرجعية
  ولا بنود جديدة؛ قيود: نفس المصدّر/المستقبِل/كود
  النشاط، والمرجعية قبل تاريخ الإشعار. المصدر رابط
  Credit Note أعلاه.

### التوقيع والتسلسل القانوني

- كل مستند v1.0 يحمل توقيع مصدّر على الأقل (I) وتوقيع
  مقدم خدمة اختياري (S): قيمة Base64 لبنية CAdES-BES
  فيها الشهادة والبصمة والتوقيع. المحتوى الموقّع هو
  المستند كله عدا قسم signatures، ببصمة SHA-256.
  التحقق عند ETA: بنية صالحة، شهادة سارية وقت الإرسال،
  صادرة للمصدّر (رقم التسجيل مطابق) أو ممثل نشط،
  وتوقيع RSA بشهادة ختم eSeal أو توقيع طبيعي معتمدة
  في مصر. المصدر: صفحتا Invoice/Credit Note أعلاه.
- التسلسل القانوني: أسماء بأحرف كبيرة بين علامتي
  تنصيص، قيم بنصها كما كُتبت (0.0 لا تصبح 0)، واسم
  المصفوفة مرة للمصفوفة ثم قبل كل عنصر (عنصران = ثلاث
  مرات). المصدر:
  `https://sdk.invoicing.eta.gov.eg/document-serialization-approach/`

> فرق مهم عن الموجود: `EtaCanonicalSerializer` الأقدم
> يكتب اسم المصفوفة قبل كل عنصر فقط (عنصران = مرتان)،
> فبصمته وتوقيعه يختلفان عن الرسمي لأي مستند فيه
> مصفوفة (invoiceLines/taxableItems/taxTotals دائمًا).
> الجديد `EtaOfficialCanonicalSerializer` يطبق الرسمي،
> و`EtaCadesActualSigner` يوقّع عليه. قبل أي إرسال
> حقيقي يجب توحيد المسار القديم (مهمة 69) على الجديد
> أو إيقافه، وإثبات عينة رسمية على preprod.

### الحدود والمواعيد الرسمية

- رمز الوصول: ساعة (expires_in=3600).
- إرسال مطابق: 422 خلال 10 دقائق + Retry-After.
- حجم الدفعة: حد مضبوط من المنظومة
  (MaximumSizeExceeded) بلا رقم منشور في صفحة الإرسال؛
  العميل لا يخترع حدًا، ويترجم الخطأ لتقسيم الدفعة.
- مهل إلغاء/رفض/اعتراض: خاصة بالنوع ومضبوطة من ETA
  (workflow parameters)؛ لا تُثبَّت في الكود.
- تقييد النداءات: 429 بمهلة Retry-After و503 عند
  ضغط عام (إعادة بعد 1–3 ثوانٍ إرشاديًا)؛ حدود منشورة
  منها Get Document وGet Document Details:
  نداءان/ثانية لكل نظام ERP، وSearch Documents
  نداءان/ثانية. المصدر:
  `https://sdk.invoicing.eta.gov.eg/apigovernance/`
- تاريخ إصدار المستند UTC ولا يكون في المستقبل
  (صفحة نوع المستند).

## برامج عالمية قورنت

- Odoo الرسمي: وحدتا `l10n_eg` و`l10n_eg_edi_eta`؛
  تسجيل Odoo كERP في بوابة ETA لأخذ Client ID/Secret،
  تجربة preprod قبل الإنتاج، أكواد فرع/نشاط/GS1 أو EGS،
  وكل موقّع يحتاج USB key من ETA أو Egypt Trust،
  والتوقيع عبر Windows virtual IoT عند الاستضافة
  السحابية لأن المفتاح على التوكن. المصدر:
  `https://www.odoo.com/documentation/master/applications/fiscal_localizations/egypt.html`
- SAP: Document and Reporting Compliance لمصر
  (CA-GTF-CSC-EDO-EG) في S/4HANA ينشئ مستندات عميل/
  مورد إلكترونية ويرسلها للمنظومة، وحزمة تكامل SAP
  لمصر فيها تدفقات إرسال وإلغاء/رفض واعتراض وتوقيع
  Egypt Trust. المصادر:
  `https://help.sap.com/doc/b870b6ebcd2e4b5890f16f4b06827064/1709.013/en-US/WN_OP1709_SPS13_EN.pdf`
  و`https://api.sap.com/odata/1.0/catalog.svc/Files('794630ac1bc84093881730a8797aded2')/$value`
- الدرس المطبق هنا كما عندهما: فصل بناء المستند عن
  التوقيع بالختم (توكن/HSM بجانب الجهاز) عن الإرسال
  والحالة، وحفظ UUID والحالة على المستند، وpreprod
  أولًا، ولا مفتاح خاص داخل ERP.

## ما نُفذ في هذه النقطة

- `EtaOfficialCanonicalSerializer`: تسلسل رسمي ببادئة
  المصفوفة، قيم خام، استبعاد signatures، بصمة SHA-256.
- `IEtaSigner` + `EtaCadesActualSigner`: CAdES-BES فوق
  النص الرسمي من أي `IEtaRawRsaKeySource` (شهادة توكن
  CNG قائمة، أو وسيط PKCS#11/HSM لاحقًا)، فحص صلاحية
  الشهادة، إدخال توقيع المصدّر.
- `EtaTestSimulationSigner`: محاكاة اختبار فقط بشهادة
  ذاتية مؤقتة موسومة، والعميل يرفض إرسالها.
- `EtaActualClient` بـHttpClient قابل للحقن:
  - إعدادات preprod/prod رسمية، سر من مزوّد وقت الطلب
    فقط، إنتاج مقفل إلا بـAllowProduction صريح.
  - OAuth Basic + grant/scope + onbehalfof اختياري،
    تخزين رمز وتجديد قبل الانتهاء، 401 تجديد وإعادة
    مرة واحدة فقط.
  - `SignAndSubmitAsync`: حجز عدم تكرار قبل الشبكة
    (مفتاح من internalID + بصمة قانونية)، حفظ
    submissionUUID/UUID/longId في مخزن قابل للحقن،
    إعادة بلا شبكة، حجز بلا نتيجة يمنع الازدواج،
    رفض ETA يسمح بإعادة بعد تصحيح، فشل توقيع يحرر
    الحجز.
  - `SubmitSignedAsync` دفعات بتحقق توقيع/رقم فريد/نوع.
  - `SubmitCreditNoteAsync`: نوع c/ec ومرجع الأصلية.
  - `GetSubmissionAsync` و`GetDocumentStatusAsync`.
  - `CancelAsync`/`RejectAsync`/`DeclineCancellationAsync`/
    `DeclineRejectionAsync`.
  - أخطاء عربية بأكواد ETA وRetry-After، بلا أسرار.
- `IEtaSubmissionStore` + تنفيذ ذاكرة؛ الحفظ الدائم في
  قاعدة البيانات تطبيق لاحق لهذه الواجهة.

## الاختبار

`Plan4EtaActualClientTests` ضد fake handler محلي:
تسلسل رسمي، عناوين بيئات، توقيع محاكاة موسوم، OAuth
Basic وعدم تسرب السر في الجسم، تخزين رمز، عدم تكرار،
رفض محاكاة وإنتاج مقفل بلا شبكة، حجز مجهول النتيجة،
رفض ثم إعادة، إشعار دائن، حالة دفعة/مستند، إلغاء/رفض/
اعتراضان، 422 بمهلة، انتهاء مهلة، دفعات غير موقعة/
مكررة. نتائج البناء والتشغيل في تقرير النقطة.

## ما يبقى قبل أي إرسال فعلي

1. حساب/تسجيل: ملف ممول في بوابة ETA وتسجيل ERP
   لTRIPLE.A في preprod أولًا ثم production، وأخذ
   Client ID/Secret لكل بيئة وحفظهما في مخزن أسرار
   الجهاز — لا في شات ولا كود.
2. ختم/شهادة: eSeal ساري من جهة اعتماد مصرية على
   توكن USB أو HSM، برقم تسجيل المكتب، ومسؤول عن
   التوكن وتجديده قبل الانتهاء؛ وسيط PKCS#11 إن لم
   يظهر التوكن كشهادة CNG.
3. توحيد المسار القديم: إصلاح/إيقاف
   `EtaCanonicalSerializer` وOAuth الجسم في
   `EtaHttpGateway` حتى لا يخرج مساران مختلفان.
4. إثبات preprod: عينة رسمية (أسماء JSON الفعلية)،
   مستند valid وinvalid، إشعار دائن، إلغاء/رفض،
   وحفظ UUID في قاعدة البيانات فعليًا.
5. بيانات تشغيل: أكواد نشاط/فرع/GS1-EGS/ضرائب
   مؤكدة، ومسؤول إرسال معيّن يراجع قبل الإنتاج
   ويفتح AllowProduction بقرار صريح.
6. لا يُدّعى إرسال فعلي حتى تظهر نتيجة preprod ثم
   إنتاج موثقة بمعرّفات المنظومة.

## توصيل preprod في الصفحة (نقطة 10، 2026-12-28)

وُصّل زر/خدمة إرسال منفصلان في صفحة الامتثال، بلا أي
إرسال فعلي في هذا العمل وبلا أسرار:

- `Services/Plan4/Eta/EtaPreprodSubmissionService.cs`:
  بيئة ما قبل الإنتاج ثابتة بنيويًا (لا حقل بيئة في
  الإعداد، و`AllowProduction=false` دائمًا) فلا إعداد
  يحوّلها لإنتاج. بوابات قبل أي شبكة: صلاحية مستقلة
  `SubmitEtaPreProduction` (مسؤول/مدير فقط)، تأكيد
  صريح، جاهزية (تفعيل + اعتماد ERP + بصمة شهادة ختم)،
  حمولة JSON غير موقّع برقم داخلي، موقّع غير محاكاة؛
  ثم `EtaActualClient` بعدم تكراره وأخطائه العربية،
  واستعلام حالة بنفس الصلاحية.
- الإعداد من متغيرات بيئة جهاز التشغيل خارج البرنامج:
  `TRIPLEA_ETA_PREPROD_ENABLED=1` للتفعيل الصريح،
  و`..._CLIENT_ID`، و`..._CLIENT_SECRET` (يُقرأ وقت
  طلب الرمز فقط ولا يظهر في أي حالة/خطأ)،
  و`..._CERT_THUMBPRINT` لشهادة ختم في مخزن ويندوز
  (توكن CNG؛ شهادة محاكاة موسومة مرفوضة)، واختياريًا
  `..._ON_BEHALF_OF`. الافتراضي كله غائب = مقفل.
- الواجهة: قسم «بيئة ما قبل الإنتاج فقط» في
  `ComplianceContent` (حمولة JSON تُلصق كما بُنيت، زر
  توقيع وإرسال بتأكيد آمن افتراضه «لا»، فحص جاهزية بلا
  اتصال، استعلام حالة)، منفصل عن المحاكاة وأزرار
  «تسجيل»؛ شريط التنبيه صار: إنتاج مقفل ولا زر له،
  وpreprod مقفل افتراضيًا.
- حدود صريحة: مخزن عدم التكرار في ذاكرة الجلسة (الحفظ
  الدائم في القاعدة لاحق)، الحمولة يزوّدها المسؤول ولا
  تُخترع، مسودات فواتير الشراء لا تُرسل (المورد
  مصدّرها)، ونجاح preprod الفعلي (عينة رسمية، valid/
  invalid، حفظ UUID) ما زال إثباتًا مطلوبًا قبل أي
  كلام عن إنتاج — وفتح الإنتاج قرار منفصل لاحق.
- اختبارات `ClaudePoint10EtaPreprodTests` ضد fake
  handler: صلاحية، قفل افتراضي بصفر شبكة، بوابات
  تأكيد/محاكاة/حمولة، إرسال لمضيفات preprod فقط مع
  إعادة بلا تكرار، رفض عربي، استعلام، وعدم تسرب سر.
