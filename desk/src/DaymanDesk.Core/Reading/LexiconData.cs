namespace DaymanDesk.Core;

/// <summary>
/// The lexicon's data. One line: language, role, phrases, written naturally (Lexicon folds them). A phrase may stand in
/// several languages with other roles: the language the page speaks decides. Within a language the first role stands.
/// </summary>
internal static class LexiconData
{
    public const string Words = @"
en Grand grand total|total due|amount due|balance due|total payable|amount payable|net payable|payable amount|payable|total to pay|amount to pay|to pay|net total|total net|net amount due|total amount due|nett total|net amt|nett amt|nett amount|total nett|please pay|pay this amount|final total|invoice total|bill total|order total|total amount payable|total invoice|bill amount|invoice amount|final amount|total rounded|rounded total|total amt rounded|total amount rounded|total after rounding|total after round|total after adj|total after rounding adj|total amt payable|total bill|sale total|sales total|nett payable|total sale|total sales|you pay|due|grand amount|total to be paid|amount to be paid|net bill|net bill amount
en Total total|totl|ttl|total amount|total amt|total price|total rm|total cost|total value|gross total|gross amount|gross|total charge|total charges|sum total|totals
en Net net|nett|net amount|net sales|net sale|total before rounding
en Amount amount|amt|sum|value
en Sub subtotal|sub total|s total|sub ttl|subttl|sub amount|total before|amount before|taxable|taxable amount|taxable value|taxable supplies|taxable sales|exempt sales|non taxable|nontaxable|items total|total items price|goods value|merchandise|merchandise total|food total|beverage total|goods total|vatable|vatable sales|vat exempt sales|zero rated|zero rated sales|vat exempt|net of tax|net of vat|before discount|before tax|gross sales|total before discount|total before tax|value of supply|amount excl|total excl|total ex|food|beverage|total taxable
en Tax tax|vat|gst|sst|cgst|sgst|igst|cess|sales tax|service tax|hst|pst|qst|tax amount|tax amt|total tax|total vat|total gst|tax total|vat total|vat amount|gst amount|gst payable|gst amt|output tax|excise|excise tax|city tax|state tax|local tax|county tax|municipality fee|municipality tax|tourism tax|government tax|govt tax|sales service tax|total sst|sst amount
en Discount discount|disc|discounts|less|total discount|savings|saving|total savings|total saving|you saved|you save|saved|amount saved|your savings|promo|promotion|coupon|offer|voucher discount|markdown|rebate|member discount|loyalty discount|discount amount|disc amt|discount amt|less discount|total discounts|total disc
en Service service|service charge|svc chg|svc charge|serv charge|srv chg|svc|s charge|service fee|delivery|delivery fee|delivery charge|delivery charges|shipping|packaging|packing|packing charge|bag charge|bag fee|gratuity|tip|tips|container charge|takeaway charge|take away charge|handling|surcharge|cover charge|service chg|eco fee|ser charge|serv chg|fee|fees|admin fee|platform fee|convenience fee|stamp duty|stamp fee|stamp
en Round rounding|round off|roundoff|round|rounding adj|rounding adjustment|rounding amt|rounding amount|rnd adj|adj|adjustment|round adj|bill rounding|cash rounding|total rounding|rounding diff|rounded off|rounding error
en Paid paid|payment|payments|tendered|tender|amount paid|amount tendered|amt tendered|amt paid|total paid|received|amount received|total payment|total tendered|total received|tendered amount|paid amount|pay|bank transfer|online|deposit|wallet|gift card|gift voucher|voucher|payment amount|amt received|amt tender|payment received|store credit|credit used|prepaid|given|total tender|cheque
en Cash cash|cash paid|cash tendered|cash received|cash tender|cash payment|cash amount|paid cash|paid in cash|cash given|cash sales
en Card card|visa|visa card|mastercard|master card|master|amex|debit|credit card|debit card|credit|bank card|visa debit|maestro|mada|knet|benefit|apple pay|google pay|samsung pay|cliq|eftpos|eft|contactless|card payment|card amount|upi|paytm|gpay|grabpay|tng|boost|touch n go|m pesa|mpesa|discover|unionpay|nets|paypal|american express|diners
en Change change|change due|cash change|your change|change amt|change amount|change given|change returned|balance returned|total change|change cash|refund change|remaining|remaining amount|changed|change cash back|cash back
en Balance balance
en Debt previous payment|last payment|monthly purchases|purchases this month|your purchases|previous balance|old balance|account balance|outstanding|outstanding balance|total outstanding|balance b f|credit limit|credit balance|new balance|current balance|net balance|last balance|customer balance
en Tip suggested tip|tip guide|suggested gratuity|tip suggestions|gratuity guide|for your convenience|suggested tips|tip suggestion|gratuity suggestions
en Points points|point|points balance|points earned|bonus points|reward points|total points|loyalty points|stars|miles
en Qty qty|quantity|total qty|total quantity|item count|items count|total items|total item|item total|no of items|number of items|no of item|items|item s|qty s|total item s|total qty s|qty total|item qty|total no of items|pcs|pieces|units|count|covers|cover|pax|guests|guest|persons|no of guests|number of guests|items sold|articles|total pcs|total pieces|total units|total number of items|item total qty|sold items|total no of item
en Item item|description|desc|price|unit price|u price|s price|uprice|rate|unit|particulars|product|products|goods|name of item|details|each|hsn|sku|cost
en Incl incl|inclusive|including|included|inc|includes|after|with|inclusive of|incl of|w
en Excl excl|exclusive|excluding|excluded|exc|exclude|exclusive of|excl of|before|without|ex|w o
en Summary tax summary|gst summary|vat summary|gst analysis|vat analysis|tax analysis|tax details|vat details|tax breakdown|vat breakdown|gst details|tax rate|vat rate|tax code|gst breakdown|vat specification|tax invoice summary|tax specification|sst summary
en InvoiceNo invoice no|invoice number|invoice num|invoice id|inv no|inv number|inv num|inv id|bill no|bill number|bill num|bill id|tax invoice no|tax invoice number|invoice nr|invoice ref|sales invoice no|invoice serial|invoice serial number|sale invoice no|no invoice|cash bill no|cash memo no|check no|check number|chk no|chk|inv|invoice code|cash invoice no|e invoice no|si no|or no|official receipt no|sales invoice number
en ReceiptNo receipt no|receipt number|receipt num|receipt id|receipt nr|rcpt no|rcpt|rec no|rcp no|receipt ref|receipt|slip no|doc no|document no|document number|doc number|docket no|docket|ticket no|ticket number|ticket id|ticket|sale no|sales no|sale id|sale number|voucher no|c s no|cash sales no|cashsale no|cash sale no|cs no|sales receipt no|sales id|memo no|note no|sales receipt number|folio no|folio|r no
en SerialNo transaction no|transaction number|transaction id|transaction|trans no|trans id|trans|trn no|tran no|tran id|txn no|txn id|txn|trx no|trx id|trx|serial no|serial number|seq no|sequence no|sequence|serial|ref no|reference no|reference|ref|reference number|ref number|trans number
en InvoiceWord invoice|tax invoice|simplified tax invoice|sales invoice|cash invoice|bill|cash bill|cash memo|retail invoice|bill of supply|e invoice|vat invoice|sale invoice|abbreviated tax invoice
en ReceiptWord receipts|sales receipt|cash receipt|official receipt|cash sale|sale|slip|cash sales receipt|sales slip|payment receipt
en No no|nr|num|number|nos|n
en Order order no|order number|order id|order|ord no|ord|queue|queue no|queue number|token|token no|call no|pickup no|pick up no|collection no|kot no|order ref|web order|collect no|waiting no
en Other table no|table number|table|tbl|tab no|cashier|cashier no|cashier id|cashier name|server|waiter|served by|staff|staff id|employee|emp no|operator|operator id|user|user id|username|clerk|salesman|salesperson|sales person|sold by|member|member no|member id|membership no|customer|customer no|customer id|cust no|customer name|customer code|cust id|cust|account no|account number|acc no|acct no|account|a c no|phone|tel|telephone|tel no|phone no|phone number|mobile|mobile no|mob|fax|fax no|contact|contact no|hotline|call|whatsapp|po box|p o box|terminal|terminal no|terminal id|term|term id|pos|pos no|pos id|till|till no|register|register no|reg|reg no|register id|counter|counter no|shift|shift no|shift id|branch|branch no|branch code|store|store no|store id|shop|shop no|station|lane|device|device id|tax no|tax id|tax number|tax reg no|tax registration no|tax registration number|tax reg|vat no|vat number|vat reg|vat reg no|vat registration|vat registration no|vat registration number|vat id|gst no|gst id|gst id no|gst reg no|gst reg|gst number|gst registration no|gstin|gstin no|gst tin|tin|tin no|tin number|trn|ntn|ntn no|strn|strn no|pan|pan no|fssai|fssai no|lic no|license no|licence no|license|cr no|c r no|cr number|commercial registration|commercial register|commercial reg|co reg no|co reg|co no|co regn no|company reg no|company registration no|company no|roc no|roc|brn|ssm|ssm no|business reg no|registration no|registration number|abn|acn|ein|crn|barcode|batch|batch no|batch id|auth|approval no|appr code|merchant no|aid|card no|card number|room|room no|pump|pump no|driver|vehicle no|plate no|awb|tracking no|ac no|exp|expiry|valid until|po no|zip|postcode|floor|level|wifi|password|permit no|min no|ptu no|accreditation no|quotation no|do no|page|version|printer|national id|job no|lot|sst id|sst no|sst reg no|gst|vat tin|club card|loyalty card|member card|membership card|bonus card|customer card|privilege card|points card|reward card|rewards card|loyalty no|loyalty number|loyalty id|loyalty|reward no|rewards no|club no
en Date date|time|invoice date|bill date|receipt date|date time|date and time|order date|order time|time in|time out|day|dated|tax date|trans date|transaction date|business date
en PrintTime printed on|printed at|print time|print date|printed|print date time|reprinted on|reprinted at|reprint time|reprint date
en CustomerCopy customer copy|guest copy|client copy|original copy|original|customer s copy
en Copy reprint|re print|reprinted|duplicate|duplicate copy|duplicate receipt|duplicate bill|duplicate invoice|copy|re printed|reprint copy|copy of invoice|copy receipt|receipt copy
en Refund refund|refunded|refund receipt|sales return|return receipt|return invoice|credit note|cash refund|return|returned|returns|void|voided|cancelled|canceled|cancellation|exchange return|refund invoice|void receipt|refund amount|total refund|credit memo|refunding|money back|goods returned|return of goods|sale return|returned goods|return slip
en Origin original invoice|original invoice no|original invoice number|original receipt no|original receipt number|original ticket|original ticket no|original bill|original bill no|original sale|original order|orig invoice|orig invoice no|orig receipt|orig receipt no|orig ticket|returned invoice|invoice returned|refund of invoice|return of invoice|for invoice|against invoice|against invoice no|refers to invoice|for receipt|against receipt
en Policy policy|within|exchange|not|exchangeable|refundable|returnable|days|only|strictly|goods sold|cannot|conditions|terms|will be|must|please|original receipt|no refund|no refunds|no return|no returns|no cash refund|non refundable|no exchange|accepted|allowed|may be|thank you|if
en Report z report|x report|z reading|x reading|z read|x read|end of day|day end|end of shift|shift close|close shift|shift report|shift end|shift summary|closing report|last invoice|first invoice|daily report|sales report|daily sales|day close|daily summary|cash count|opening cash|closing cash|cash in drawer|net sales total|total transactions|no of transactions|number of transactions|sales summary|summary report|cash up|cashier report|sales by category|hourly sales|opening float|gross sales total|number of invoices|no of invoices|no of bills|total bills|report|total invoices|invoice count|transaction count|opening balance|closing balance|daily closing|day closing|shift closing|closing shift|closing summary|expected cash|expected amount|expected in drawer|actual cash|counted cash|cash difference|over short|cash over|cash short|short over|number of receipts|no of receipts|receipts count|receipt count|total receipts|number of sales|no of sales|first receipt|last receipt|total returns|total refunds|refunds total|total cash sales|total card sales|total voids|bills count|bill count|cash expenses|payouts|z no|z count
en Kitchen kitchen|kot|kitchen order|kitchen copy|order ticket|kitchen ticket|bar order|kitchen print|preparation|prep ticket|bar copy|kds
en PreBill pre bill|test sale|test receipt|test invoice|sample receipt|demo sale|deposit only|deposit paid only|advance deposit|booking deposit|training only|training receipt|training sale|practice mode|prebill|proforma|pro forma|proforma invoice|unpaid|not paid|quotation|quote|estimate|price quote|provisional|provisional bill|preview|print preview|receipt preview|invoice preview|pre receipt|prereceipt|pre check|pre invoice|draft|draft invoice|this is not a receipt|not a receipt|not a valid receipt|draft bill|sales order|quotation only|bill preview|check print|training mode|training|test print|delivery note|delivery order|packing slip|packing list|hold bill|suspended|parked sale|layaway|interim bill|not an official receipt|this is not an official receipt|temporary bill|awaiting payment|pending payment|not a tax invoice|not a tax receipt|not an invoice|this is not an invoice|this is not a tax invoice|for reference only|non fiscal|non fiscal receipt|table bill not paid|bill not paid|not yet paid|payment due later|unpaid bill|not settled|payment pending
en Check guest check|check|guest bill
en Slip mid|tid|rrn|stan|approval code|auth code|auth no|authorization code|merchant id|approved|approval|merchant copy|authorization|authorisation|pin verified|no signature required|signature|cardholder|cardholder copy|application label|tvr|tsi|arqc|issuer|acquirer|entry mode|chip read|declined|terminal copy|bank copy|i agree to pay|sale approved
en Voucher receipt voucher|payment voucher|cash in|cash out|paid in|paid out|petty cash|deposit receipt|gift card balance|top up|account statement|statement of account|statement|cash drop|safe drop|pay in|pay out|no sale|open drawer|top up receipt|balance inquiry
ar Grand بعد الخصم والضريبة|بعد الخصم|الصافي بعد الخصم|الإجمالي بعد الخصم|المجموع بعد الخصم|الإجمالي بعد الضريبة|الإجمالي العام|الإجمالي النهائي|المجموع النهائي|المجموع الكلي|الإجمالي الكلي|إجمالي الفاتورة|مجموع الفاتورة|قيمة الفاتورة|مبلغ الفاتورة|المبلغ المطلوب|المبلغ الإجمالي|المطلوب|المستحق|المبلغ المستحق|المطلوب دفعه|الواجب دفعه|الواجب الدفع|صافي الفاتورة|صافي المبلغ|صافي القيمة|الإجمالي المستحق|القيمة الإجمالية|إجمالي المبلغ|إجمالي المبلغ المستحق|المجموع العام|المبلغ النهائي|السعر النهائي|للدفع|المستحق للدفع|المستحق الدفع|المبلغ الواجب دفعه|صافي الإجمالي|الإجمالي الصافي|المجموع الصافي|صافي المجموع|صافي المستحق|الصافي للدفع|المطلوب للدفع|الصافي المطلوب|إجمالي الحساب|قيمة الطلب|إجمالي الطلب|مجموع الطلب|المجموع المطلوب|الإجمالي المطلوب|المبلغ الصافي|القيمة الصافية|جملة الفاتورة|المبلغ الكلي|القيمة الكلية|الصافي النهائي|المبلغ المطلوب دفعه|المطلوب سداده
ar Total الإجمالي|المجموع|إجمالي القيمة|إجمالي السعر|مجموع القيمة|الحساب|التوتال|توتال|الجملة|مجموع الكلي|السعر الكلي|السعر الإجمالي
ar Net الصافي
ar Amount المبلغ|القيمة
ar Sub المجموع الفرعي|الإجمالي الفرعي|الخاضع للضريبة|المبلغ الخاضع للضريبة|الإجمالي الخاضع للضريبة|إجمالي الأصناف|مجموع الأصناف|مجموع المواد|إجمالي المواد|المجموع الجزئي|الإجمالي الجزئي|الإجمالي الأولي|قيمة الأصناف|قيمة المواد|معفى من الضريبة|قيمة البضاعة|إجمالي المبيعات|مجموع المبيعات|مجموع السلع|إجمالي السلع|الفرعي|غير خاضع للضريبة|المجموع الأولي|المبلغ الفرعي
ar Tax الضريبة|ضريبة المبيعات|ضريبة القيمة المضافة|القيمة المضافة|ض ق م|ض م|الضرائب|قيمة الضريبة|مبلغ الضريبة|إجمالي الضريبة|مجموع الضريبة|ضريبة خاصة|ضريبة عامة|ضريبة الخدمة|إجمالي ضريبة القيمة المضافة|مجموع ضريبة القيمة المضافة|ضريبة البلدية|رسوم بلدية|الضريبة المضافة|ضريبة الدخل|ضريبه
ar Discount الخصم|حسم|تخفيض|قيمة الخصم|إجمالي الخصم|مجموع الخصم|الخصومات|إجمالي الخصومات|وفرت|التوفير|لقد وفرت|مبلغ الخصم|قيمة الحسم|كوبون|تنزيل|التنزيلات|كوبون خصم|مجموع الحسم
ar Service خدمة|رسوم الخدمة|بدل خدمة|التوصيل|رسوم التوصيل|أجور التوصيل|أجرة التوصيل|قيمة التوصيل|خدمة التوصيل|ديليفري|دليفري|بقشيش|إكرامية|رسوم|تغليف|رسوم التغليف|رسوم إضافية|إضافات|الشحن|رسوم الشحن|مصاريف|أجور النقل|النقل|عمولة|العمولة|مصاريف إدارية|رسوم إدارية|رسوم التحصيل|دمغة|طابع|رسم طابع|طوابع|رسم دمغة|الطابع الجبائي|طابع جبائي
ar Round التقريب|جبر الكسر|جبر الكسور|جبر|تدوير|فرق التقريب|قيمة التقريب|كسور|فروقات
ar Paid المدفوع|المقبوض|الواصل|المستلم|المبلغ المدفوع|المبلغ المستلم|المبلغ المقبوض|الدفع|الدفعة|إجمالي المدفوع|مجموع المدفوع|المدفوعات|طريقة الدفع|المسدد|تحويل بنكي|تحويل|المبلغ الواصل|قسيمة|الدفع بواسطة|دفعات|قسيمة شراء|قسيمة هدية|قسيمة مشتريات
ar Cash نقدا|نقدي|كاش|نقد|دفع نقدي|نقدية|المدفوع نقدا|مبلغ نقدي|المبلغ النقدي|دفع كاش|عملة نقدية
ar Card بطاقة|فيزا|شبكة|مدى|ماستر|ماستر كارد|بطاقة ائتمان|بطاقة بنكية|بطاقة الائتمان|كي نت|كليك|محفظة|زين كاش|بنك|صراف|إنستا باي|انستاباي|فودافون كاش|كريدت|ائتمان|دفع الكتروني|دفع بالبطاقة|بينيفت|ابل باي
ar Change الباقي|المتبقي|الباقي للزبون|الباقي للعميل|الفكة|الراجع|المبلغ المتبقي|المبلغ الباقي|الباقي نقدا|الباقي المستحق|باقي المبلغ|المرجع للزبون|المرجع للعميل|المرتجع للزبون|المرتجع للعميل|الراجع للزبون|الراجع للعميل
ar Balance الرصيد
ar Debt مشتريات الشهر|مشترياتك هذا الشهر|مشتريات هذا الشهر|مشترياتك|إجمالي مشترياتك|رصيد سابق|الدفعة السابقة|دفعة سابقة|الرصيد السابق|ذمة|ذمم|الدين السابق|الرصيد الحالي|رصيد العميل|الرصيد الجديد|حساب سابق|الدين|مجموع الذمة|الرصيد بعد
ar Points نقاطك السابقة|النقاط السابقة|نقاط|نقطة|رصيد النقاط|نقاط الولاء|مجموع النقاط|إجمالي النقاط|نقاط هذه الزيارة|رصيدك من النقاط|نقاطك|النقاط المكتسبة
ar Qty عدد|الكمية|عدد الأصناف|عدد القطع|عدد المواد|إجمالي الكمية|مجموع الكميات|إجمالي الكميات|مجموع الكمية|الكميات|القطع|حبة|حبات|مجموع القطع|إجمالي القطع|عدد السلع|عدد الوجبات|عدد الأشخاص|الأشخاص|إجمالي العدد|مجموع العدد|عدد المنتجات|كمية الأصناف|إجمالي عدد الأصناف
ar Item الصنف|الأصناف|البيان|السعر|سعر الوحدة|المادة|الوصف|السلعة|الوحدة|المنتج|اسم الصنف|اسم المادة|السعر الإفرادي|إفرادي|التفاصيل|سعر القطعة
ar Incl شامل|شاملة|يشمل|شاملا|متضمن|متضمنة|بعد|مع|مشمول
ar Excl قبل|بدون|غير شامل|غير شاملة|لا يشمل|من دون|دون
ar Summary ملخص الضريبة|تفاصيل الضريبة|نسبة الضريبة|تحليل الضريبة|فئة الضريبة
ar InvoiceNo رقم الفاتورة|فاتورة رقم|رقم الفاتورة الضريبية|رقم الفاتورة الالكترونية|رقم الشيك|شيك رقم|رقم الفاتورة التسلسلي|الرقم المرجعي للفاتورة|تسلسل الفاتورة|رقم فاتورة المبيعات|فاتورة مبيعات رقم|رقم المبيعات|فاتورة ضريبية رقم|فاتورة ضريبية مبسطة رقم|فاتورة نقدية رقم
ar ReceiptNo رقم البون|بون رقم|البون|رقم الإيصال|إيصال رقم|رقم الوصل|وصل رقم|رقم السند|سند رقم|رقم المستند|رقم التذكرة|تذكرة رقم|رقم الكشف|رقم القسيمة|رقم البيع|رقم الوثيقة
ar SerialNo رقم الحركة|رقم العملية|رقم المعاملة|الرقم التسلسلي|المسلسل|التسلسل|الرقم المتسلسل|رقم المرجع|الرقم المرجعي|رقم القيد|المرجع
ar InvoiceWord فاتورة|فاتورة ضريبية|فاتورة ضريبية مبسطة|فاتورة مبيعات|فاتورة نقدية|فاتورة بيع|فاتورة نقدا|فاتورة مبسطة|شيك|فاتورة كاش|فاتورة زبون|فاتورة مبيعات نقدية|فاتورة الكترونية
ar ReceiptWord إيصال|وصل|سند|إيصال بيع|وصل بيع|كشف
ar No رقم
ar Order رقم الطلب|طلب رقم|الطلب|دور|رقم الدور|رقم الانتظار|رقمك|الرقم اليومي|رقم اليوم|رقم النداء
ar Other رقم الطاولة|طاولة|طاولة رقم|الكاشير|أمين الصندوق|البائع|المستخدم|الموظف|الرقم الضريبي|رقم التسجيل الضريبي|رقم التسجيل|الرقم الموحد|تسجيل ضريبي|البطاقة الضريبية|سجل تجاري|رقم السجل|رقم السجل التجاري|س ت|هاتف|تلفون|تليفون|جوال|موبايل|رقم الهاتف|رقم الجوال|رقم الموبايل|واتساب|واتس|للتواصل|للاستفسار|للتوصيل|للطلب|للحجز|فاكس|فرع|صندوق|رقم الصندوق|نقطة البيع|الجهاز|رقم الجهاز|وردية|رقم الوردية|شفت|العميل|الزبون|رقم العميل|رقم الزبون|اسم العميل|اسم الزبون|رقم الحساب|المندوب|السائق|ص ب|الرمز البريدي|باركود|ترخيص|رقم الترخيص|رقم الرخصة|رخصة|الويتر|النادل|الجرسون|الكابتن|المحاسب|شارع|مفوض|رقم البطاقة|رقم العضوية|الصالة|القسم|الغرفة|رقم الموافقة|رمز الموافقة|المحطة|الرقم الوطني|الرقم الوطني للمنشأة|الرقم القومي|المنشأة|المستودع|رقم الكاشير|رقم المستخدم|رقم الموظف|رقم الفرع|بطاقة الولاء|بطاقة العضوية|بطاقة العميل|بطاقة الزبون|بطاقة النقاط|بطاقة النادي
ar Date التاريخ|الوقت|الساعة|تاريخ الفاتورة|تاريخ البيع|التاريخ والوقت|اليوم|وقت الطلب|تاريخ الطلب|تاريخ الإصدار
ar PrintTime وقت الطباعة|تاريخ الطباعة|طبع في|طبعت في|الطباعة|تاريخ ووقت الطباعة
ar CustomerCopy نسخة العميل|نسخة الزبون|النسخة الأصلية|الأصل|نسخة المشتري|نسخة أصلية
ar Copy نسخة مكررة|نسخة|إعادة طباعة|معاد طباعتها|مكرر|مكررة|صورة|صورة طبق الأصل|نسخة معادة|طبق الأصل|بدل فاقد|نسخة ثانية|معاد الطباعة
ar Refund مرتجع|مرجع مبيعات|مردود|مردودات|مرتجعات|استرجاع|إرجاع|إشعار دائن|مسترد|فاتورة مرتجع|مرتجع مبيعات|مردودات مبيعات|استرداد|ملغي|ملغاة|إلغاء|تم الإلغاء|تم إلغاء الفاتورة|فاتورة ملغاة|فاتورة ملغية|فاتورة إرجاع|فاتورة مرتجعات|ملغية|سند مرتجع|إيصال مرتجع|إرجاع بضاعة|رد مبيعات|مبيعات مرتجعة|مرتجعات مبيعات|استرجاع مبيعات
ar Origin الفاتورة الأصلية|رقم الفاتورة الأصلية|فاتورة البيع الأصلية|الإيصال الأصلي|رقم الإيصال الأصلي|فاتورة الأصل|رقم فاتورة الأصل|الفاتورة المرتجعة|رقم الفاتورة المرتجعة|مرتجع من فاتورة|مرتجع من فاتورة رقم|عن فاتورة|عن فاتورة رقم|للفاتورة رقم|مقابل فاتورة رقم
ar Policy سياسة|خلال|يمكن|استبدال|غير|لا يسترد|لا ترد|لا يرد|لا تستبدل|لا يستبدل|لا يمكن|أيام|شرط|شروط|يرجى|الرجاء|لا يوجد|لا|بدون فاتورة|شكرا
ar Report تقرير يومي|التقرير اليومي|تقرير الإغلاق|تقرير إغلاق|تقرير الوردية|تقرير نهاية اليوم|عدد الحركات|رصيد أول المدة|عدد العمليات|رصيد افتتاحي|المتوقع في الدرج|تقرير|إغلاق|إغلاق الصندوق|نهاية اليوم|نهاية الوردية|من فاتورة رقم|إلى فاتورة رقم|أول فاتورة|آخر فاتورة|عدد الفواتير|كشف حساب يومي|إقفال|تقفيل|جرد|مبيعات اليوم|ملخص المبيعات|حركة الصندوق|رصيد الصندوق|تقرير المبيعات|إغلاق اليوم|إغلاق الشفت|فتح الصندوق|تسليم الصندوق|تسليم وردية|كشف مبيعات|اغلاق وردية|الرصيد الافتتاحي|رصيد الإغلاق|الرصيد الختامي|النقد المتوقع|المتوقع|النقد الفعلي|المبلغ الفعلي|العجز والزيادة|فرق الصندوق|عدد الإيصالات|عدد المبيعات|إجمالي المرتجعات|مجموع المرتجعات|إجمالي النقدي|إغلاق يومي|الإغلاق اليومي|ملخص اليوم|ملخص الوردية|المصروفات|صافي المبيعات|إجمالي مبيعات اليوم|تقرير إغلاق|تقرير إغلاق الصندوق|تقرير إغلاق الوردية|تقرير الوردية
ar Kitchen مطبخ|تحضير|طلب تحضير|نسخة المطبخ|للمطبخ|طلب مطبخ|نسخة التحضير
ar PreBill تسعيرة|بيع تجريبي|عملية تجريبية|فاتورة اختبار|بيع وهمي|عربون فقط|سند عربون|إيصال عربون|تدريب فقط|وضع التدريب|فاتورة تدريب|فاتورة تدريبية|فاتورة تجريبية|تسعير|فاتورة مبدئية|مبدئية|مبدئي|غير مدفوعة|غير مدفوع|حساب غير مدفوع|فاتورة غير مدفوعة|طلب غير مدفوع|الحساب غير مدفوع|عرض سعر|عرض أسعار|فاتورة أولية|حساب مبدئي|كشف طاولة|حساب طاولة|حساب مؤقت|فاتورة معلقة|فاتورة مفتوحة|للمعاينة|للمعاينة فقط|معاينة قبل الطباعة|معاينة الفاتورة|الفاتورة لم تغلق|لم تغلق|بدون دفع|تجربة طباعة|طباعة تجريبية|غير مسددة|لم تدفع|مسودة|طلبية|سند تسليم|إذن تسليم|مذكرة تسليم|أمر بيع|فاتورة مؤقتة|مؤقتة|ليست فاتورة|هذه ليست فاتورة|بانتظار الدفع|شيك مبدئي|تدريب|طلب شراء|سعر عرض|أسعار عرض|ليس فاتورة|لا يعتبر فاتورة|لا تعتبر فاتورة|ليس إيصال|غير صالح كفاتورة|هذا ليس إيصالا|هذا ليس إيصال|فاتورة غير نهائية|كشف مبدئي|غير نهائية|للمراجعة فقط|غير صالحة كفاتورة|لا تصلح كفاتورة|لا تصلح فاتورة|لم يتم الدفع|لم يتم الدفع بعد|لم يدفع بعد|كشف حساب الطاولة|حساب الطاولة|قبل الدفع|لم تسدد|لم يسدد|حساب قبل الدفع|فاتورة قبل الدفع|كشف قبل الدفع|حساب مبدئي
ar Slip نسخة التاجر|تمت الموافقة|عملية مقبولة|عملية ناجحة|نسخة البنك|توقيع|حامل البطاقة|رمز التفويض|شراء مقبول|مقبولة|رقم التفويض|كود الموافقة|تمت العملية بنجاح|معرف التاجر|معرف الجهاز
ar Voucher سند قبض|سند صرف|إيداع|سحب|سند قيد|كشف حساب|دفعة على الحساب|شحن رصيد|إيصال استلام نقدية
tr Grand genel toplam|ödenecek tutar|ödenecek|toplam tutar|ödenecek toplam|fatura toplamı|vergiler dahil toplam|toplam ödenecek|kdv dahil toplam|genel tutar|fiş toplamı|hesap toplamı|net tutar|son tutar|toplam ödenecek tutar
tr Grand toplam kdv dahil
tr Total toplam|topl|top|tutar toplam|yekün|toplam tl
tr Amount tutar|tutarı
tr Sub ara toplam|aratoplam|mal hizmet toplam tutarı|kdv matrahı|matrah|kdv hariç|kdv siz toplam|vergisiz tutar|mal hizmet tutarı|kdv hariç toplam
tr Tax kdv|topkdv|top kdv|toplam kdv|kdv toplam|kdv tutarı|vergi|kdv toplamı|hesaplanan kdv|ötv|toplam vergi|vergi toplamı
tr Discount indirim|iskonto|toplam indirim|toplam iskonto|indirim tutarı|kazancınız|kampanya|ind
tr Service servis ücreti|servis bedeli|servis|kuver|teslimat|gönderim ücreti|kargo|paket ücreti|bahşiş|teslimat ücreti|garsoniye|damga vergisi
tr Round yuvarlama|küsurat|yuvarlama farkı
tr Paid ödenen|ödeme|alınan|alınan para|alınan tutar|verilen|tahsilat|ödenen tutar|yemek kartı|sodexo|multinet|ticket restaurant|setcard|havale
tr Cash nakit|peşin|nakit ödeme|nakit tl
tr Card temassız|kredi kartı|kredi|banka kartı|k kartı|kart|kredi k|kkartı|banka kredi kartı
tr Change para üstü|paraüstü|üstü|p üstü|kalan|para üstü tl
tr Balance bakiye
tr Debt önceki bakiye|devreden|eski bakiye
tr Points puan|kazanılan puan|toplam puan|puan bakiyesi
tr Qty adet|miktar|toplam adet|ürün sayısı|ürün adedi|kalem|adedi|toplam miktar|kişi sayısı|kişi|toplam ürün|ad
tr Item ürün|açıklama|fiyat|birim fiyat|birim|cinsi|ürün adı|b fiyat|malzeme
tr Incl dahil|dahildir|sonrası
tr Excl hariç|öncesi|hariçtir
tr InvoiceNo fatura no|fatura numarası|fatura sıra no|fat no|belge no|belge numarası|irsaliye no
tr ReceiptNo fiş no|fiş numarası|fiş|sıra no|makbuz no|fiş sıra no
tr SerialNo işlem no|seri no|referans no|işlem numarası|seri sıra no
tr InvoiceWord fatura|e fatura|e arşiv fatura|satış faturası|bilgi fişi
tr ReceiptWord makbuz|satış fişi|perakende satış fişi
tr No numara|numarası
tr Order sipariş no|sipariş
tr Other masa|masa no|garson|kasiyer|kasa|kasa no|vergi no|vergi dairesi|vergi numarası|vkn|tckn|tc no|mersis no|mersis|z no|ekü no|mf no|telefon|gsm|müşteri|müşteri no|terminal no|şube|kullanıcı|personel|kurye|adres|onay no|onay kodu|işyeri no|ticaret sicil no|tic sic no|v d|vd|ekran|vardiya|sadakat kartı|müşteri kartı|üye kartı
tr Date tarih|saat|fatura tarihi|düzenleme tarihi|tarih saat
tr PrintTime basım tarihi|yazdırma tarihi
tr CustomerCopy müşteri nüshası|müşteri kopyası|asıl
tr Copy kopya|nüsha|suret|mükerrer|ikinci nüsha|tekrar baskı
tr Refund iade|gider pusulası|iade faturası|iade fişi|iptal|iptal fişi|iptal edildi|satış iadesi|iade makbuzu|ürün iadesi|geri ödeme|iade tutarı
tr Slip onaylandı|işlem onaylandı|işyeri nüshası|işyeri kopyası|provizyon|satış onayı
tr Origin orijinal fiş|orijinal fatura|asıl fiş|iade edilen fiş|iade edilen fatura|ilgili fiş|orijinal fiş no
tr Policy iade edilmez|değişim|gün içinde|içinde|yapılmaz|kabul edilmez|iade ve değişim|içerisinde
tr Report kapanış|günlük kapanış|kasadaki nakit|açılış bakiyesi|işlem adedi|fiş sayısı|fiş adedi|işlem sayısı|satış raporu|z raporu|x raporu|gün sonu|gün sonu raporu|rapor|raporu|kasa raporu|günlük rapor|kasa kapanış|brüt satış|net satış|toplam satış|açılış kasası|kapanış kasası|müşteri sayısı|kasa farkı|x okuma|z okuma
tr Kitchen mutfak|mutfak fişi|hazırlık|mutfak siparişi
tr PreBill ön hesap|proforma fatura|teklif|fiyat teklifi|taslak|mali değeri yoktur|mali değeri yok|bilgi fişi|fiş yerine geçmez|fatura yerine geçmez|hesap özeti|ön fiş
tr Check adisyon|hesap pusulası|hesap fişi
fr Grand total ttc|net à payer|à payer|total à payer|montant ttc|montant à payer|total général|montant total|net ttc|reste à payer|montant dû|total dû|total net|montant total ttc|total facture|total ticket|ttc|total ttc à payer|total net à payer
fr Grand total tva comprise|total tva incluse
fr Total total eur|total euro|total euros|ttl ttc|somme|total du ticket|montant total eur
fr Amount montant|prix total
fr Sub sous total|soustotal|s total|total ht|montant ht|ht|total hors taxe|total hors taxes|hors taxe|hors taxes|base ht|net ht|total net ht|s t|base|sous total ht
fr Tax tva|taxe|taxes|total tva|montant tva|total taxes|tps|tvq
fr Discount remise|remises|réduction|réductions|rabais|total remise|escompte|avantage|économie|vous économisez|total remises|bon de réduction
fr Service service compris|pourboire|livraison|frais de livraison|frais de service|emballage|frais de port|frais|timbre fiscal|timbre|droit de timbre
fr Round arrondi|arrondis|ajustement
fr Paid payé|règlement|versé|montant reçu|montant payé|paiement|titre restaurant|chèque|tickets restaurant|encaissé|donné|montant versé|réglé|virement|regle
fr Cash espèces|espèce|comptant|en espèces
fr Card carte bancaire|cb|carte bleue|carte|carte de crédit|cb emv|sans contact|cb sans contact|carte de paiement
fr Change rendu|monnaie|monnaie rendue|rendu monnaie|à rendre|monnaie à rendre|rendu espèces|rendu client
fr Balance solde
fr Debt ancien solde|solde précédent|nouveau solde
fr Points point fidélité|points fidélité|solde points|points cumulés|vos points|points acquis
fr Qty nombre d articles|nb articles|articles|article s|article|qté|quantité|nbre articles|nb d articles|nombre articles|couverts|nb couverts|nombre de couverts|total articles|pièces|nb lignes
fr Item désignation|libellé|prix|prix unitaire|pu|p u|produit|pu ttc|p u ttc
fr Incl compris|inclus|incluse|comprise|toutes taxes comprises|dont
fr Excl hors|sans
fr Summary détail tva|taux tva|ventilation tva|taux|code tva|détail de la tva
fr InvoiceNo facture no|no facture|no de facture|numéro de facture|numéro facture|facture numéro|note no|no note|facture nr|facture n|n facture|n de facture|réf facture
fr ReceiptNo ticket n|n ticket|no de ticket|no ticket|numéro de ticket|numéro ticket|ticket numéro|reçu no|reçu n|no reçu|bon no|bon n|justificatif no|ticket de caisse no|ticket de caisse n|no de reçu
fr SerialNo no transaction|no de transaction|transaction n|no pièce|numéro de transaction|n transaction
fr InvoiceWord facture|facturette|facture client|note
fr ReceiptWord ticket de caisse|reçu|justificatif|ticket client
fr No numéro
fr Order commande|no commande|commande no|n commande|no de commande|bipeur|no bipeur|n d appel|numéro d appel
fr Other table n|serveur|serveuse|caisse|caissier|caissière|vendeur|vendeuse|no de table|siret|siren|no siret|no tva|tva intracommunautaire|tva intracom|n tva|n siret|no de tva|rcs|ape|naf|code ape|code naf|no client|client|téléphone|tél|ice|patente|if|rc|cnss|matricule fiscal|mf|identifiant fiscal|opérateur|adresse|caisse n|magasin|hôte|salle|carte fidélité|carte de fidélité|carte client|carte du club
fr Date date heure|heure|le|date de facture|date facture
fr PrintTime imprimé le|édité le|date d impression|réimprimé le
fr CustomerCopy exemplaire client|copie client
fr Copy duplicata|copie|réimpression|double
fr Refund avoir|remboursement|retour|remboursé|annulation|annulé|ticket annulé|ticket de retour|retour marchandise|facture d avoir|bon de retour|ticket avoir|note de crédit|retour article|retour client|remboursement client
fr Slip autorisation|no autorisation|no auto|transaction approuvée|paiement accepté|paiement accepte|ticket commerçant|copie commerçant|contrat|débit|carte bancaire sans contact|montant réel
fr Origin ticket d origine|facture d origine|ticket initial|facture initiale|ticket original|facture originale|sur facture|sur ticket|réf ticket|réf facture
fr Policy échange|échangé|ni repris ni échangé|sous|jours|ne sont|délai|conserver|échangeable|remboursable|merci
fr Report rapport z|rapport x|rapport|clôture|ticket z|ticket x|clôture de caisse|fin de journée|z de caisse|x de caisse|bande z|synthèse|z caisse|nombre de tickets|fond de caisse|clôture journalière|lecture x|lecture z|x lecture|entrée de caisse|sortie de caisse|ventes brutes|ventes nettes|ca net|ca brut|ca ttc|ca ht|chiffre d affaires|nb clients|nb tickets|nombre de clients|nombre de ventes|solde caisse|total espèces|total cb|écart de caisse|recette du jour|total des ventes
fr Kitchen cuisine|bon de cuisine|bon cuisine|bon de commande cuisine|bon de fabrication|bon de préparation
fr PreBill devis|facture proforma|note provisoire|provisoire|ceci n est pas une facture|non payé|bon de livraison|bon de commande|non réglé|ticket provisoire|en attente|offre de prix|offre de|offre commerciale|estimation|simulation|ceci n est pas un ticket|ceci n est pas un ticket de caisse|pas un ticket de caisse|pré note|prénote|addition provisoire|document non fiscal|sans valeur fiscale|n est pas une facture
fr Check addition|l addition
es Grand total a pagar|a pagar|importe total|total factura|valor a pagar|total general|monto total|total a cancelar|importe a pagar|monto a pagar|total final|neto a pagar|total pagar|valor total|total ticket|total venta|total cuenta|total de la venta|total compra
es Grand total iva incluido|total iva incl|total iva inc|total impuestos incluidos
es Total total eur|importe|total pesos|total mxn|total cop|total soles|total s|total us|total clp|total ars|total bs|total gs
es Amount monto|valor
es Net neto|total neto
es Sub base imponible|base imp|base gravable|op gravada|op gravadas|gravado|total gravado|importe neto|gravada|sub tot|valor venta|op exonerada|op exoneradas|total sin iva|sin iva|sin impuestos|neto gravado|total sin impuestos|exento|total exento|valor antes de iva|total bruto|gravadas|valor gravado
es Tax iva|i v a|igv|i g v|itbis|impuesto|impuestos|total iva|total impuestos|cuota iva|cuota|importe iva|ieps|impoconsumo|impto|ipoconsumo|inc|impuesto al consumo|isv|impto consumo|total igv|imp consumo|valor iva
es Discount descuento|descuentos|dto|dcto|desc|total descuento|ahorro|usted ahorró|ha ahorrado|total descuentos|promoción|rebaja|su ahorro|ahorro total|dscto|bonificación
es Service propina|servicio|cargo por servicio|envío|domicilio|costo de envío|cubierto|cubiertos|gastos de envío|recargo|propina voluntaria|serv
es Round redondeo|ajuste|ajuste redondeo|ajuste al peso|ajuste sencillo
es Paid pago|pagado|entregado|recibido|entrega|su pago|total pagado|importe entregado|importe pagado|valor recibido|valor pagado|forma de pago|transferencia|monto pagado|monto recibido|pagó con|paga con|cheque|importe recibido|bizum|nequi|daviplata|yape|plin
es Cash efectivo|contado|efectivo recibido|efvo|en efectivo|pago efectivo|metálico|pago en efectivo
es Card sin contacto|tarjeta|tarjeta de crédito|tarjeta crédito|tarjeta débito|tarjeta de débito|t crédito|t débito|tarjeta bancaria|tarj|débito|crédito|tarjeta visa|datafono
es Change cambio|vuelto|su cambio|devuelta|vueltas|su vuelto|a devolver|devuelto|vuelta|cambios|cambio efectivo
es Balance saldo
es Debt saldo anterior|saldo pendiente|saldo actual|deuda|nuevo saldo
es Tip propina sugerida|sugerencia de propina|propinas sugeridas
es Points puntos|puntos acumulados|total puntos|saldo de puntos|sus puntos|puntos ganados
es Qty cantidad|cant|artículos|total artículos|no artículos|unidades|núm artículos|total unidades|no de artículos|cant artículos|uds|piezas|total piezas|comensales|personas|articulos vendidos|total items vendidos|no de items|total productos|nro items
es Item descripción|precio|producto|precio unitario|p unit|p unitario|concepto|detalle|pvp|artículo|ud|v unit|vr unit
es Incl incluido|incluidos|incluye|con|incluida
es Excl sin|antes de|antes del|antes
es Summary desglose iva|detalle iva|resumen iva|desglose de iva|tipo iva|discriminación iva|detalle de impuestos|desglose de impuestos|resumen impuestos|detalle impuestos|tarifa iva|tarifa
es InvoiceNo factura no|no factura|factura n|n factura|no de factura|número de factura|número factura|factura número|factura simplificada no|factura simplificada n|factura nro|nro factura|factura de venta no|factura electrónica no|factura electrónica de venta no|folio fiscal|num factura|factura num|boleta no|boleta n|no boleta|boleta nro|boleta electrónica no|boleta de venta no|boleta electrónica n|número de boleta|boleta electrónica|factura electrónica|factura de venta|factura electrónica de venta|sistema pos no|factura simplificada
es ReceiptNo tique no|tique n|no tique|ticket nro|nro ticket|ticket num|núm ticket|número de ticket|no de ticket|recibo no|recibo n|no recibo|comprobante no|comprobante|comp no|cbte no|nro comprobante|no comprobante|número de recibo|tiquete no|tiquete|nota no|nota de venta no|nota de venta|remisión no|núm operación|tique|no de operación|documento no|doc nro|no doc|consecutivo|nro doc|numero de tique|no de nota
es SerialNo no transacción|transacción|número de transacción|no operación|operación|no de transacción|transacción no|referencia|no referencia|nro transaccion|nro operación|correlativo
es InvoiceWord factura|boleta|boleta de venta|factura b|factura a|factura c|cuenta de cobro
es ReceiptWord recibo|recibo de caja|nota de consumo|ticket de venta|tique de venta|comprobante de pago
es No número|nro|núm
es Order pedido|no pedido|pedido no|orden|no orden|orden no|no de orden|turno|comanda|avisador
es Other mesa|no mesa|mesa no|camarero|mesero|mesera|cajero|cajera|caja|caja no|no caja|vendedor|atendido por|le atendió|atendió|cliente|no cliente|nif|cif|dni|rfc|ruc|r u c|rut|r u t|nit|n i t|cuit|c u i t|rnc|rtn|cédula|c c|cc|ced|iibb|ing brutos|teléfono|tlf|tfno|móvil|celular|cel|sucursal|tienda|usuario|empleado|autorización|no autorización|no aprobación|aprobación|resolución|resolución dian|resolución no|cae|cai|cuf|cufe|cude|timbrado|ncf|e ncf|código|código postal|c p|cp|régimen fiscal|operador|local|terminal no|llamar|dirección|afiliación|sala|salón|punto de venta|p v|pto vta|inicio de actividades|habilitación|rango|serie|lugar de expedición|registradora|domicilio fiscal|no serie|tarjeta cliente|tarjeta de cliente|tarjeta de fidelización|tarjeta fidelidad|tarjeta socio|tarjeta club
es Date fecha|hora|fecha hora|fecha de emisión|fecha emisión|fecha y hora|fecha de expedición|fecha venta|fecha factura
es PrintTime impreso el|impreso|fecha de impresión|fecha impresión|hora de impresión
es CustomerCopy copia cliente|copia para el cliente|copia del cliente
es Copy copia|reimpresión|duplicado|reimpreso|copia simple|copia de factura
es Refund abono|factura de abono|devolución|nota de crédito|reembolso|factura rectificativa|anulado|anulación|cancelado|anulada|ticket devolución|devoluciones|nota crédito|reintegro|cancelada|devolución de venta|ticket de devolución|vale de devolución|abonos|anular
es Slip operación aprobada|transacción aprobada|aprobada|copia comercio|copia para el comercio|comercio|autorizado|autorizada|venta aprobada
es Origin ticket original|factura original|ticket origen|ticket de origen|factura origen|factura de origen|factura rectificada|ticket devuelto|recibo original|ref ticket|ref factura|de factura|sobre factura
es Policy no se aceptan|plazo|días|dentro de|no se admiten|cambios y devoluciones|admiten|presentar|para cambios|para cualquier|conserve|indispensable|imprescindible|sin ticket|no hay|válido|para devoluciones|aceptan|garantía|solo|gracias
es Report corte z|corte x|corte de caja|cierre de caja|cierre|cierre z|cierre x|reporte|informe|informe z|informe x|informe diario|arqueo|arqueo de caja|corte|cuadre de caja|total ventas|cierre de turno|fin de día|corte parcial|reporte z|reporte x|cierre diario|resumen de ventas|ventas del día|comprobante de informe diario|fondo de caja|ventas brutas|ventas netas|número de tickets|no de tickets|número de ventas|saldo inicial|saldo final|efectivo en caja|efectivo esperado|apertura de caja|lectura x|lectura z|diferencia de caja|total efectivo|total tarjetas
es Kitchen cocina|comanda cocina|comanda de cocina|barra pedido|ticket de cocina
es PreBill precuenta|pre cuenta|presupuesto|cotización|factura proforma|estado de cuenta|cuenta provisional|albarán|nota de entrega|cuenta parcial|prefactura|pre factura|por pagar|pendiente de pago|orden de venta|cuenta preliminar|no es un ticket|esto no es un ticket|no es factura|esto no es una factura|no válido como factura|no válido como ticket|documento no válido|sin valor fiscal|documento no fiscal|nota previa
es Check la cuenta|cuenta
pt Grand total a pagar|valor a pagar|valor total|total geral|total final|valor total r|valor a pagar r|total líquido|valor líquido|total da compra|total da conta|valor da compra
pt Total total r|total eur|total iva incluído|total com iva
pt Net líquido
pt Sub incidência|valor tributável|total ilíquido|total sem iva|sem iva|valor dos produtos|total dos produtos|valor total dos produtos|total bruto|total produtos|base de cálculo|soma
pt Tax imposto|impostos|icms|iss|tributos|total imposto|total de iva|total impostos|valor aproximado dos tributos|valor aprox dos tributos|trib aprox r|trib aprox|informação dos tributos totais incidentes|tributos totais incidentes|val aprox tributos|total tributos|total do iva|tributos incidentes|lei federal|valor do icms|iva
pt Discount desconto|descontos|desc total|total desconto|total descontos|poupança|poupou|você economizou|economia|total de descontos|desconto total|valor do desconto|desc
pt Service gorjeta|taxa de serviço|serviço|taxa de entrega|entrega ao domicílio|couvert|frete|taxa serviço|taxa entrega|acréscimo|acréscimos|portes|taxa de embalagem
pt Round arredondamento|arred
pt Paid pagamento|valor pago|valor recebido|forma de pagamento|recebido|entregue|total pago|pix|vale refeição|vale alimentação|transferência|meio de pagamento|mb way|pagos|valor entregue|pago
pt Cash dinheiro|numerário|em dinheiro|pagamento em dinheiro
pt Card cartão|cartão de crédito|cartão de débito|cartão crédito|cartão débito|multibanco|crédito visa|tef|crédito|débito
pt Change troco|troco r|valor do troco
pt Balance saldo
pt Debt saldo devedor|fiado
pt Points pontos|total de pontos|saldo de pontos|pontos acumulados
pt Qty quantidade|qtd|qtde|total de itens|qtd total de itens|qtd itens|itens|no de artigos|artigos|total artigos|número de artigos|peças|qtde total de itens|qtd de itens|quantidade de itens|quantidade total de itens|total itens|qtd artigos|no artigos|pessoas
pt Item descrição|preço|artigo|produto|valor unitário|vl unit|vl item|vl total|preço unitário|un|valor item|vl tot
pt Incl incluído|incluídos|incluso|inclui|com
pt Excl sem|antes de impostos
pt Summary resumo iva|resumo do iva|quadro de iva|taxa iva|detalhe iva|resumo de impostos|taxas de iva|taxa de iva
pt InvoiceNo fatura no|fatura n|fatura recibo|fatura recibo no|fatura simplificada|fatura simplificada no|no fatura|número da fatura|fatura|nfc e no|nfce no|nfce n|nfc e n|nf e no|nota fiscal no|nota fiscal n|número da nota|no da nota|no da nota fiscal|nota fiscal|extrato no|cupom fiscal no|cfe no|sat no|no nota fiscal|número nfc e|factura recibo|factura simplificada|fs|ft|fr no|nfc e
pt ReceiptNo recibo|talão no|talão|cupom no|cupom|no cupom|ccf|coo|talão de venda|no do cupom|no talão|venda a dinheiro no|venda no|no venda|venda|no documento|documento|nr documento
pt SerialNo nsu|no transação|transação|número da transação
pt InvoiceWord cupom fiscal|cupom fiscal eletrônico|documento auxiliar da nota fiscal|venda a dinheiro
pt Order no pedido|pedido|no do pedido|senha|comanda
pt Other nif|cnpj|cpf|contribuinte|no contribuinte|nif cliente|ie|i e|im|inscrição estadual|inscrição municipal|empregado|funcionário|caixa|no caixa|mesa|operador|atendente|garçom|vendedor|telefone|telemóvel|loja|chave de acesso|protocolo|protocolo de autorização|série|atcud|certificado|processado por programa certificado|programa certificado|no certificado|capital social|matrícula|cons reg com|utilizador|consumidor|consumidor não identificado|cod|código|cliente|cartão cliente|cartão fidelidade|cartão de fidelidade
pt Date data|data hora|data de emissão|emissão|data emissão|hora|data e hora|data da venda
pt PrintTime impresso em|data de impressão|reimpresso em
pt CustomerCopy via do cliente|via consumidor|via cliente|original
pt Copy segunda via|2a via|2 via|2o via|reimpressão|cópia|duplicado
pt Refund devolução|nota de crédito|estorno|reembolso|cancelamento|anulado|devolvido|nota de devolução|cancelado|devoluções|talão de devolução|vale de devolução|reembolsado
pt Slip transação aprovada|aprovado|aprovada|via estabelecimento|cópia comerciante|cópia do comerciante|autorizado
pt Origin fatura original|documento original|talão original|documento de origem|fatura de origem|recibo original
pt Policy troca|trocas|no prazo|prazo|dias|mediante|apresentação|trocas e devoluções|até|trocas somente|não efetuamos|não aceitamos|obrigado
pt Report redução z|leitura x|leitura z|fecho de caixa|fechamento de caixa|fechamento|fecho|relatório|relatório z|fecho do dia|fecho de turno|resumo do dia|abertura de caixa|suprimento|sangria|vendas brutas|vendas líquidas|número de vendas|número de talões|saldo inicial|saldo final|dinheiro em caixa|total de vendas|total vendas
pt Kitchen cozinha|pedido de cozinha|pedido cozinha|produção|via cozinha|copa
pt PreBill orçamento|consulta de mesa|pré conta|preconta|não serve de fatura|este documento não serve de fatura|conferência de mesa|conferência|guia de remessa|guia de transporte|fatura proforma|encomenda|parcial de mesa|não é fatura|não é um recibo|documento não fiscal|não fiscal|sem valor fiscal
pt Check conta
de Grand gesamtbetrag|gesamtsumme|zu zahlen|zahlbetrag|endbetrag|rechnungsbetrag|gesamt|summe brutto|gesamt brutto|bruttobetrag|total brutto|zu bezahlen|endsumme|summe eur|gesamt eur|betrag gesamt|brutto gesamt|bruttosumme|rechnungssumme|gesamtpreis
de Total summe|brutto|total chf|total fr|total eur
de Amount betrag|preis
de Sub zwischensumme|netto|nettobetrag|netto gesamt|warenwert|zw summe|zwischentotal|nettosumme|summe netto|gesamt netto|warenwert netto|zws|netto summe|total netto
de Tax mwst|ust|mehrwertsteuer|umsatzsteuer|steuer|mwst betrag|steuerbetrag|summe mwst|gesamt mwst|mwst gesamt|mwst total|zzgl mwst|ust betrag
de Discount rabatt|nachlass|ermäßigung|preisvorteil|sie sparen|ersparnis|gespart|coupon rabatt|aktion|skonto|preisnachlass
de Service trinkgeld|liefergebühr|lieferkosten|versandkosten|versand|bedienungsgeld|servicegebühr|zustellgebühr|verpackung|lieferung
de Round rundung|gerundet|rundungsdifferenz
de Paid gegeben|bezahlt|zahlung|erhalten|geg|gezahlt|zahlart|gutschein|betrag erhalten|überweisung|gegeben eur
de Cash bar|bargeld|barzahlung|gegeben bar|bar eur|bar gegeben|bar chf|bar bezahlt
de Card karte|ec karte|ec|kartenzahlung|girocard|kreditkarte|ec cash|giro|ec lastschrift|lastschrift|debitkarte|mit karte|twint|postcard|kontaktlos
de Change rückgeld|zurück|wechselgeld|rückgeld bar|retour|rückgabe|rueckgeld|zurueck
de Balance saldo
de Debt guthaben|restguthaben|offener betrag|kontostand
de Points punkte|treuepunkte|gesammelte punkte|punktestand|punkte gesamt|punktesaldo|bonuspunkte
de Qty menge|anzahl|artikelanzahl|anzahl artikel|posten|stück|stk|anz|artikel|anzahl posten|gesamtanzahl|summe artikel|personen|gäste|positionen
de Item bezeichnung|einzelpreis|e preis|einzel|artikelbezeichnung|beschreibung|ep|ware
de Incl inkl|enthalten|inklusive|einschl|einschließlich|darin|enth|davon|enthaltene
de Excl exkl|zzgl|ohne|vor
de Summary steuersatz|mwst satz|steueraufstellung|mwst übersicht|ust satz|mwst aufstellung
de InvoiceNo rechnung nr|rechnungsnummer|rechnungs nr|rechnungsnr|rechnung no|re nr|rg nr|rechn nr|rechnung nummer|rechnung|faktura nr
de ReceiptNo beleg nr|belegnummer|belegnr|bon nr|bonnummer|bonnr|kassenbon nr|quittung nr|quittungsnummer|beleg|kassenbon|bon|kassenbeleg nr|kassenbeleg|quittung
de SerialNo transaktion|transaktionsnummer|ta nr|trace nr|transaktionsnr|vorgangsnummer|vorgang|vorgangs nr|tse transaktion|tse transaktionsnummer|trans nr
de No nummer|lfd nr
de Order bestellung|bestellnummer|bestell nr|bestellung nr|abholnummer
de Other tisch|tisch nr|tischnummer|kellner|kasse|kasse nr|kassen nr|kassierer|kassiererin|bediener|es bediente sie|bedient von|verkäufer|steuernummer|steuer nr|st nr|ust id|ustid|ust idnr|ust id nr|ustidnr|uid|uid nr|hrb|kunde|kunden nr|kundennummer|telefon|filiale|markt|terminal nr|seriennummer|tse seriennummer|signaturzähler|signatur|tse|genehmigungs nr|gast|mitarbeiter|bedienung|hr nr|handelsregister|fn|atu|che|vu nr|autorisierungsnummer|schicht|kundenkarte|bonuskarte|payback
de Date datum|uhrzeit|zeit|uhr|rechnungsdatum|belegdatum|lieferdatum|datum uhrzeit|leistungsdatum
de PrintTime gedruckt am|druckdatum|gedruckt|nachgedruckt am
de CustomerCopy kundenbeleg|kundenkopie
de Copy kopie|duplikat|zweitschrift|nachdruck|rechnungskopie|belegkopie|wiederholungsdruck
de Refund storno|gutschrift|rückerstattung|erstattung|stornorechnung|retourenbeleg|stornobeleg|stornierung|warenrückgabe|storniert|retoure|retouren|rückgabe|rückgabebeleg|warenrücknahme|rücknahme|rückzahlung|erstattungsbeleg
de Slip händlerbeleg|kartenzahlung|genehmigt|zahlung erfolgt|transaktion genehmigt|ta nr|vu nummer|contactless zahlung|as proc code
de Origin originalbeleg|originalrechnung|ursprungsbeleg|originalbon|original beleg|original rechnung|ursprungsrechnung|zu rechnung|zu rechnung nr|zu beleg|zu beleg nr|zu bon|zu bon nr|bezug rechnung|ursprünglicher beleg|ursprüngliche rechnung
de Policy umtausch|innerhalb|tagen|tage|gegen vorlage|vom umtausch|ausgeschlossen|nur mit|kassenbon aufbewahren|bei umtausch|umtausch nur|danke|vielen dank
de Report tagesabschluss|z bericht|x bericht|z abschlag|x abschlag|kassenbericht|bericht|kassenabschluss|schichtabschluss|tagesumsatz|z bon|x bon|tagesbericht|bedienerabschluss|kassensturz|bruttoumsatz|nettoumsatz|anzahl belege|anzahl bons|anzahl kunden|anfangsbestand|endbestand|bargeldbestand|kassenbestand|kassendifferenz|gesamtumsatz|umsatz gesamt|x abfrage|z abfrage
de Kitchen küche|küchenbon|bestellbon|küchenbeleg|theke|thekenbon|ausschank
de PreBill angebot|proforma rechnung|zwischenrechnung|vorläufige rechnung|kostenvoranschlag|lieferschein|keine rechnung|dies ist keine rechnung|auftrag|auftragsbestätigung|unbezahlt|offen|vorabrechnung|kein kassenbon|kein beleg|kein kassenbeleg|zwischenbeleg|dies ist kein beleg|gästerechnung vorläufig|informationsbon
it Grand totale complessivo|totale dovuto|totale da pagare|importo dovuto|totale euro|importo totale|da pagare|totale documento|totale fattura|totale a pagare|totale generale|totale scontrino|tot complessivo|totale eur|totale conto
it Grand totale iva inclusa|totale iva compresa|totale iva incl
it Total totale|tot|tot euro|tot eur
it Amount importo
it Sub subtotale|sub totale|imponibile|totale imponibile|totale senza iva|totale parziale|parziale|tot imponibile
it Tax iva|totale iva|imposta|importo iva|imposte|iva totale|tot iva
it Discount sconto|sconti|totale sconti|risparmio|totale sconto|sconto cliente|hai risparmiato|buono sconto|abbuono
it Service servizio|coperto|coperti|mancia|consegna|spese di consegna|spedizione|spese di spedizione|supplemento|marca da bollo|bollo|imposta di bollo
it Round arrotondamento|arrot
it Paid pagato|importo pagato|totale pagato|ricevuto|pagamento|buoni pasto|non riscosso|bonifico|importo ricevuto|versato|acconto
it Cash contanti|contante|pagamento contante|pagamento contanti|in contanti|pagato contanti
it Card senza contatto|carta|bancomat|carta di credito|carta di debito|pagamento elettronico|elettronico|pagobancomat|carta credito|carta debito|pagato elettronico
it Change resto|resto euro|resto contanti|resto eur
it Points punti|totale punti|saldo punti|punti accumulati|punti fedeltà
it Qty quantità|articoli|pezzi|n pezzi|n articoli|numero articoli|qtà|totale pezzi|pz|totale articoli|colli|numero pezzi
it Item descrizione|prezzo|prezzo unitario|prezzo euro|reparto|articolo
it Incl incluso|inclusa|compreso|compresa|di cui
it Excl senza|escluso|esclusa|prima
it Summary dettaglio iva|riepilogo iva|aliquota|aliquote|aliquota iva
it InvoiceNo fattura n|fattura no|n fattura|numero fattura|fattura numero|fattura|documento n|documento no|doc n|documento commerciale n|documento commerciale no|fattura nr|numero documento
it ReceiptNo scontrino n|scontrino no|scontrino|numero scontrino|ricevuta n|ricevuta no|ricevuta|ricevuta fiscale|n scontrino|scontrino nr|scontrino fiscale n|ricevuta fiscale n|n documento|n ricevuta
it SerialNo transazione|n transazione|operazione n
it InvoiceWord documento commerciale|fattura immediata
it Order ordine|n ordine|ordine n|numero ordine|comanda n|turno
it Other tavolo|tavolo n|cameriere|cassa|cassiere|operatore|p iva|partita iva|p i|c f|cod fisc|codice fiscale|telefono|cliente|negozio|rea|cassa n|punto vendita|rt|matricola rt|codice lotteria|numero verde|cap soc|azzeramento|reg imprese|via|addetto|sede legale|carta fedeltà|tessera|carta cliente
it Date ora|data ora|data documento|data e ora|data
it PrintTime stampato il|data stampa|ristampato il
it CustomerCopy copia cliente
it Copy ristampa|duplicato|copia conforme|copia
it Refund reso|nota di credito|rimborso|annullo|annullato|annullamento|documento annullato|reso merce|storno|nota credito|resi|scontrino di reso|documento di reso|reso cliente|rimborsato
it Slip transazione approvata|transazione eseguita|transazione autorizzata|operazione approvata|acquisto|esercente|eserc|num aut|cod aut|aut|copia esercente|copia negoziante|carta di credito contactless
it Origin scontrino originale|documento originale|scontrino di riferimento|documento di riferimento|ricevuta originale|scontrino reso|rif scontrino|rif documento|rif fattura|su scontrino
it Policy cambio merce|entro|giorni|presentare|non si effettuano|si effettuano|conservare|esibire|grazie
it Report chiusura giornaliera|chiusura|rapporto|chiusura cassa|chiusura fiscale|lettura giornaliera|lettura x|chiusura z|rapporto finanziario|rapporto z|incasso giornaliero|corrispettivi|fondo cassa|vendite lorde|vendite nette|numero scontrini|n scontrini|saldo iniziale|saldo finale|contanti in cassa|totale vendite|totale incasso|differenza cassa
it Kitchen cucina|comanda cucina|ordine cucina
it PreBill offerta|preventivo|preconto|pre conto|proforma|estratto conto|bolla|ddt|non fiscale|documento non fiscale|scontrino non fiscale|non valido ai fini fiscali|non è uno scontrino|conto provvisorio|pre scontrino
it Check conto
fa Grand قابل پرداخت|مبلغ قابل پرداخت|جمع کل فاکتور|مبلغ نهایی|خالص پرداختی|جمع نهایی|مبلغ کل فاکتور|جمع قابل پرداخت|خالص فاکتور|مبلغ خالص|قیمت نهایی|مبلغ کل قابل پرداخت|جمع کل قابل پرداخت|خالص قابل پرداخت|مبلغ پرداختی
fa Total جمع کل|جمع|مبلغ کل|مجموع کل|جمع فاکتور|کل مبلغ|جمع مبلغ|قیمت کل
fa Sub جمع اقلام|جمع جزء|مجموع اقلام|جمع کالاها|جمع قبل از تخفیف|مبلغ ناخالص|ناخالص
fa Tax مالیات|ارزش افزوده|مالیات بر ارزش افزوده|عوارض|مالیات و عوارض|مالیات ارزش افزوده|جمع مالیات
fa Discount تخفیف|جمع تخفیف|مبلغ تخفیف|سود شما|تخفیفات|مجموع تخفیف|سود شما از خرید
fa Service حق سرویس|سرویس|هزینه ارسال|پیک|هزینه پیک|انعام|بسته بندی|هزینه بسته بندی|حق خدمت|کرایه|هزینه حمل
fa Round رند|گرد کردن|سرراست
fa Paid پرداخت شده|پرداختی|پرداخت|دریافتی|دریافت شده|مبلغ دریافتی|واریز|کارت به کارت
fa Cash نقدی|نقد|پرداخت نقدی|وجه نقد
fa Card کارتخوان|کارت|کارت بانکی|پوز|پرداخت با کارت|کارت خوان|پرداخت کارتی
fa Change باقیمانده|بقیه|باقی پول|بقیه پول
fa Balance مانده
fa Debt مانده قبلی|بدهی|مانده حساب|بدهی قبلی|مانده از قبل
fa Points امتیاز|امتیازات
fa Qty تعداد|تعداد اقلام|مقدار|تعداد کل|جمع تعداد|تعداد کالا|نفرات|تعداد نفرات
fa Item شرح|شرح کالا|کالا|نام کالا|فی|قیمت|قیمت واحد|مبلغ واحد|ردیف|نام غذا
fa Incl با احتساب|پس از|بعد از
fa Excl قبل از|بدون احتساب|پیش از
fa InvoiceNo شماره فاکتور|فاکتور شماره|شماره صورتحساب|شماره صورت حساب|ش فاکتور|سریال فاکتور
fa ReceiptNo شماره فیش|فیش شماره|شماره رسید|رسید شماره|شماره قبض|فیش|قبض|شماره سند|ش فیش
fa SerialNo شماره تراکنش|شماره پیگیری|شماره سریال|شماره مرجع|سریال
fa InvoiceWord فاکتور|فاکتور فروش|صورتحساب|صورت حساب|فاکتور فروش کالا
fa ReceiptWord رسید|رسید فروش
fa No شماره|ش
fa Order شماره سفارش|سفارش|سفارش شماره|شماره نوبت|نوبت
fa Other میز|شماره میز|صندوق دار|صندوقدار|کاربر|فروشنده|گارسون|مشتری|نام مشتری|کد مشتری|کد اقتصادی|شماره اقتصادی|شناسه ملی|شماره ثبت|تلفن|تلفن همراه|موبایل|همراه|شعبه|ترمینال|کد پستی|شماره پایانه|پذیرنده|آدرس|اشتراک|شماره اشتراک|کد رهگیری|شیفت
fa Date تاریخ|ساعت|زمان|تاریخ فاکتور|تاریخ و ساعت
fa PrintTime تاریخ چاپ|زمان چاپ|ساعت چاپ
fa CustomerCopy نسخه مشتری
fa Copy المثنی|کپی|چاپ مجدد|نسخه دوم|رونوشت
fa Refund مرجوعی|برگشت از فروش|عودت|برگشتی|فاکتور برگشتی|باطل شد|ابطال|باطل شده|مرجوع|برگشت فروش
fa Slip تراکنش موفق|نسخه پذیرنده|تایید شد
fa Origin فاکتور اصلی|شماره فاکتور اصلی
fa Policy تعویض|پس گرفته|پس گرفته نمی شود|روز|ظرف|مهلت
fa Report گزارش|بستن صندوق|پایان روز|گزارش روزانه|گزارش فروش|گزارش صندوق|پایان شیفت|بستن شیفت|فروش ناخالص|فروش خالص|تعداد فاکتور|موجودی اول|موجودی صندوق|کل فروش
fa Kitchen آشپزخانه|سفارش آشپزخانه|فیش آشپزخانه|فیش آشپز
fa PreBill پیش فاکتور|پیشفاکتور|تسویه نشده|پرداخت نشده|موقت|فاکتور موقت|این فاکتور نیست|پیش صورتحساب
ur Grand قابل ادائیگی|واجب الادا|کل قابل ادائیگی|مجموعی رقم|قابل ادا رقم|کل واجب الادا|حتمی رقم|صافی رقم|بل کی رقم|کل بل
ur Total کل|کل رقم|کل میزان|میزان|ٹوٹل|ٹوٹل رقم|گرینڈ ٹوٹل|مجموعی|کل قیمت|ٹوٹل بل
ur Sub ذیلی کل|سب ٹوٹل|ذیلی میزان
ur Tax ٹیکس|جی ایس ٹی|سیلز ٹیکس|کل ٹیکس|جی ایس ٹی رقم
ur Discount رعایت|چھوٹ|ڈسکاؤنٹ|کل رعایت|بچت
ur Service سروس چارجز|سروس|ڈیلیوری|ڈیلیوری چارجز|سروس چارج|ترسیل
ur Paid ادا شدہ|ادائیگی|وصول شدہ|وصول|ادا شدہ رقم|موصول|وصول رقم|ادا کی گئی رقم
ur Cash نقد رقم|کیش|نقد وصول|نقد ادائیگی|نقد
ur Card کارڈ|کریڈٹ کارڈ|ڈیبٹ کارڈ|ایزی پیسہ|جاز کیش
ur Change بقایا|باقی رقم|بقایا رقم|واپس|واپسی رقم|بقیہ رقم
ur Debt سابقہ بقایا|پچھلا بقایا|کھاتہ|سابقہ بیلنس
ur Qty تعداد|مقدار|کل تعداد|تعداد اشیاء|کل اشیاء|عدد اشیاء
ur Item تفصیل|آئٹم|شے|قیمت|نرخ|ریٹ|اشیاء
ur Incl سمیت|شامل ہے
ur Excl کے بغیر|سے پہلے|علاوہ
ur InvoiceNo بل نمبر|انوائس نمبر|انوائس
ur ReceiptNo رسید نمبر|پرچی نمبر|سلپ نمبر
ur InvoiceWord بل|کیش میمو|کیش بل
ur No نمبر
ur Order آرڈر نمبر|آرڈر|ٹوکن|ٹوکن نمبر
ur Other ٹیبل نمبر|ٹیبل|کیشیئر|کیشیر|ویٹر|گاہک|گاہک کا نام|فون|فون نمبر|موبائل|موبائل نمبر|برانچ|این ٹی این|کسٹمر|سیلزمین|پتہ|کاؤنٹر
ur Date تاریخ|وقت|مورخہ
ur Copy نقل|دوبارہ پرنٹ|ڈپلیکیٹ|کاپی
ur Refund واپسی|ریفنڈ|واپس شدہ|منسوخ|واپسی بل
ur Origin اصل بل|اصل بل نمبر|اصل رسید
ur Policy واپس نہیں|تبدیل|دن کے اندر|دن|تبدیلی|نہیں ہوگا|نہیں ہوگی|واپس یا تبدیل
ur Report رپورٹ|روزانہ رپورٹ|زیڈ رپورٹ|کلوزنگ|کل فروخت|خالص فروخت|بلوں کی تعداد|ابتدائی رقم
ur Kitchen باورچی خانہ|کچن|کچن آرڈر
ur PreBill کچا بل|تخمینہ|کوٹیشن|غیر ادا شدہ
ku Grand کۆی گشتی|کۆی کۆتایی|کۆی گشتی پارە|سەرجەمی گشتی|کۆی پسوولە|کۆی وەسڵ|پارەی داواکراو|بڕی کۆتایی|کۆی گشتی بڕ|کۆتا نرخ|نرخی کۆتایی
ku Total کۆ|سەرجەم|کۆی نرخ|کۆی پارە|کۆی|گشتی|کۆی نرخی گشتی
ku Sub کۆی لاوەکی|کۆی بەرهەم|کۆی کاڵا|کۆی پێش داشکاندن
ku Tax باج|باجی فرۆش|باجی فرۆشتن
ku Discount داشکاندن|داشکان|داشکێنراو|بڕی داشکاندن
ku Service گەیاندن|خزمەتگوزاری|کرێی گەیاندن|کرێی خزمەتگوزاری
ku Paid پارەی دراو|دراو|وەرگیراو|پارەی وەرگیراو|پارەدان|بڕی دراو|درا
ku Cash نەختینە|کاش|پارەی نەختینە
ku Card کارتی بانکی|بە کارت
ku Change ماوە|گەڕاوە|باقی|پارەی گەڕاوە|پارەی ماوە|گەڕانەوەی پارە
ku Debt قەرز|قەرزی پێشوو|قەرزی کۆن|کۆی قەرز
ku Qty دانە|ژمارەی کاڵا|بڕ|ژمارەی دانە|عەدەد
ku Item کاڵا|نرخ|بابەت|ناوی کاڵا|جۆر|نرخی تاک
ku InvoiceNo ژمارەی پسوولە|ژمارەی وەسڵ|پسوولەی ژمارە|ژ پسوولە|ژ وەسڵ|ژمارە پسوولە|ژمارە وەسڵ|وەسڵی ژمارە|پسولە ژمارە|ژمارەی پسولە|ژمارەی فاتورە
ku InvoiceWord پسوولە|وەسڵ|پسولە|فاتوورە|وەسڵی فرۆشتن|پسوولەی فرۆشتن
ku No ژمارە|ژمارەی|ژ
ku Order ژمارەی داواکاری|داواکاری
ku Other مێز|ژمارەی مێز|کاشێر|کاشیەر|کڕیار|ناوی کڕیار|تەلەفۆن|مۆبایل|لق|فرۆشیار|بەکارهێنەر|ژمارەی مۆبایل|ناونیشان|ژمارەی تەلەفۆن
ku Date بەروار|کات|ڕێکەوت|ڕۆژ|کاتژمێر|بەرواری پسوولە
ku Copy کۆپی|دووبارە چاپکراو|چاپی دووبارە
ku Refund گەڕاندنەوە|گەڕێنراوە|گەڕاندنەوەی کاڵا|هەڵوەشاوە|پسوولەی گەڕاندنەوە
ku Policy ناگۆڕدرێتەوە|گۆڕینەوە|لە ماوەی|وەرناگیرێتەوە|ناگیرێتەوە
ku Report ڕاپۆرت|ڕاپۆرتی ڕۆژانە|داخستنی سندوق|کۆی فرۆش|ژمارەی پسوولەکان|پارەی سندوق
ku Kitchen چێشتخانە|مەتبەخ
ku PreBill نرخنامە|پسوولەی کاتی|نەدراو|پارەی نەدراو
id Grand jumlah besar|jumlah keseluruhan|total bayar|jumlah perlu dibayar|jumlah bayaran|total pembayaran|total tagihan|total belanja|jumlah perlu bayar|total akhir|total harus dibayar|harus dibayar|jumlah bayar|total keseluruhan|total transaksi|jumlah akhir|jumlah selepas pelarasan|jumlah genap|jumlah bersih|tagihan|total yang harus dibayar|total semua
id Total jumlah|total harga|total rp|jumlah rm|jumlah harga|jml|jumlah rp|jumlah total|total idr|jumlah jualan
id Sub sub jumlah|subjumlah|jumlah kecil|dpp|harga sebelum pajak|jumlah sebelum cukai|total sebelum pajak|total sebelum diskon|harga jual
id Tax pajak|ppn|pb1|cukai|pajak resto|pajak restoran|cukai jualan|cukai perkhidmatan|total pajak|jumlah cukai|pb 1|pajak pb1
id Discount diskon|diskaun|potongan|hemat|anda hemat|total diskon|potongan harga|anda jimat|jimat|penjimatan|jumlah diskaun|promo diskon|disc item|disc total
id Service biaya layanan|servis|caj perkhidmatan|ongkir|ongkos kirim|biaya kirim|biaya pengiriman|penghantaran|caj penghantaran|biaya kemasan|biaya servis|caj servis|biaya admin|kemasan|layanan
id Round pembulatan|pelarasan|pelarasan pembundaran|pembundaran|penggenapan|pelarasan penggenapan
id Paid bayar|dibayar|pembayaran|bayaran|uang diterima|diterima|uang muka|qris|gopay|ovo|dana|shopeepay|transfer|jumlah diterima|jumlah dibayar|duit diterima|total dibayar|uang bayar
id Cash tunai|uang tunai|bayar tunai|bayaran tunai|cash rp|tunai rp|kontan
id Card kartu|kartu kredit|kartu debit|debit bca|kad|kad kredit|kad debit|kredit
id Change kembali|kembalian|baki|uang kembali|baki tunai|wang baki|baki dipulangkan|kmbali|uang kembalian|sisa uang
id Balance sisa
id Debt sisa tagihan|baki terdahulu|hutang|kekurangan
id Points poin|mata ganjaran|total poin|saldo poin|poin anda
id Qty kuantiti|jumlah item|jml item|jumlah barang|total barang|bil item|jumlah kuantiti|jumlah unit|total qty item|bilangan item|banyaknya|total produk|jumlah produk|bilangan barang|item terjual
id Item barang|harga|harga satuan|perihal|keterangan|nama barang|satuan|butiran|harga seunit|deskripsi
id Incl termasuk|selepas|setelah|sudah termasuk|sesudah
id Excl sebelum|belum termasuk|tidak termasuk|tanpa
id InvoiceNo no invois|no faktur|nomor faktur|no bil|nombor bil|nomor invoice|no invoice id|nombor invois|faktur no|bil no|invois no|nomor bill|no bill id|no inv
id ReceiptNo no struk|nomor struk|no nota|nomor nota|no resit|nombor resit|nota no|nota|struk|struk no|resit no|no kwitansi|no bon|nomor kwitansi|resit|kwitansi|id struk|id nota|no penjualan
id SerialNo no transaksi|nomor transaksi|no trx|id transaksi|transaksi|kode transaksi|no urut|no rujukan|no trans|nombor transaksi|no referensi|no ref
id InvoiceWord faktur|invois|bil|invois cukai|invois cukai ringkas|faktur penjualan|faktur pajak
id No nomor|nombor|nomer
id Order pesanan|no pesanan|nomor pesanan|no order|no antrian|antrian|nomor antrian|no giliran|giliran
id Other meja|no meja|nomor meja|kasir|juruwang|pelayan|pelanggan|nama pelanggan|npwp|no telp|telp|telepon|hp|no hp|cabang|cawangan|toko|kedai|no cukai|no gst|no pendaftaran|no syarikat|no sst|id kasir|mesin|no mesin|alamat|no member|jurujual|no kasir|nib|pramusaji|ref bank|no kad|kartu member|kartu anggota|kartu pelanggan
id Date tarikh|tanggal|tgl|jam|masa|waktu|tarikh masa|tgl jam|tanggal jam|tgl transaksi|tarikh invois|masa keluar
id PrintTime dicetak|tanggal cetak|waktu cetak|dicetak pada|tarikh cetak|tgl cetak|cetak pada
id CustomerCopy salinan pelanggan
id Copy cetak ulang|salinan|cetak semula|copy struk|reprint struk
id Refund retur|pengembalian|bayaran balik|nota kredit|pembatalan|retur penjualan|dibatalkan|pulangan|batal|struk retur|nota retur|barang kembali|refund
id Slip disetujui|transaksi disetujui|salinan pedagang|salinan toko|kod kelulusan|diluluskan|kode persetujuan
id Origin struk asli|struk asal|nota asal|resit asal|faktur asal|no struk asal|invois asal
id Policy ditukar|dikembalikan|tidak dapat|hari|tukar|barang yang sudah|yang dijual|tidak boleh|dalam tempoh|pemulangan|sahaja|ditukarkan|komplain|terima kasih
id Report laporan|tutup kasir|tutup shift|laporan harian|rekap|laporan penjualan|laporan jualan|tutup kaunter|tutup hari|rekap penjualan|modal awal|kas awal|setoran|laporan z|penjualan kotor|penjualan bersih|total penjualan|jumlah transaksi|jumlah struk|saldo awal|saldo akhir|uang di laci|selisih kas|jualan kasar|jualan bersih|jumlah jualan
id Kitchen dapur|pesanan dapur|order dapur|tiket dapur|bagian dapur
id PreBill belum bayar|belum lunas|sebut harga|bill sementara|belum dibayar|surat jalan|nota pesanan|penawaran|tagihan sementara|bil sementara|bukan bukti pembayaran|nota sementara|pre struk|bukan struk|bukan nota|bukan bukti bayar|bukan resit|bukan resit rasmi
hi Grand कुल राशि|कुल योग|देय राशि|भुगतान योग्य|कुल देय|अंतिम राशि|शुद्ध राशि|कुल देय राशि|कुल बिल|भुगतान योग्य राशि|बिल राशि|शुद्ध देय|नेट राशि|महायोग
hi Total कुल|योग|टोटल|जोड़|कुल जोड़|कुल मूल्य|कुल रकम
hi Amount राशि|रकम
hi Sub उप योग|उप कुल|सब टोटल|कर योग्य राशि|कर योग्य मूल्य|उप जोड़|कर पूर्व राशि
hi Tax कर|जीएसटी|सीजीएसटी|एसजीएसटी|आईजीएसटी|वैट|टैक्स|कुल कर|कर राशि|कुल जीएसटी|कुल टैक्स
hi Discount छूट|डिस्काउंट|कुल छूट|बचत|आपकी बचत|कुल बचत
hi Service सेवा शुल्क|सर्विस चार्ज|डिलीवरी|डिलीवरी शुल्क|पैकिंग|पैकिंग शुल्क|पैकेजिंग शुल्क
hi Round राउंड ऑफ|पूर्णांकन|राउंड ऑफ़|राउंडिंग
hi Paid भुगतान|प्राप्त|प्राप्त राशि|भुगतान किया|जमा|दी गई राशि|भुगतान राशि|यूपीआई|पेटीएम
hi Cash नकद|नगद|कैश|नकद भुगतान|नकद प्राप्त
hi Card कार्ड|क्रेडिट कार्ड|डेबिट कार्ड
hi Change वापस|बाकी|शेष|वापस राशि|शेष राशि|वापसी राशि|छुट्टा|खुल्ला
hi Debt पिछला बकाया|बकाया|पुराना बकाया
hi Qty मात्रा|नग|कुल मात्रा|कुल नग|कुल आइटम|आइटम संख्या|कुल वस्तुएं|कुल सामान
hi Item विवरण|दर|वस्तु|मूल्य|आइटम|नाम|सामान|भाव
hi Incl सहित|सम्मिलित|शामिल
hi Excl रहित|से पहले|छोड़कर
hi InvoiceNo बिल नंबर|बिल नं|बिल संख्या|चालान नंबर|चालान नं|चालान संख्या|इनवॉइस नंबर|इनवॉइस नं|इनवॉइस संख्या|बिल क्रमांक|बीजक संख्या|इन्वॉइस नंबर|इन्वॉइस नं|बिल क्र
hi ReceiptNo रसीद नंबर|रसीद नं|रसीद संख्या|रसीद क्रमांक|पर्ची नंबर
hi InvoiceWord बिल|चालान|इनवॉइस|कर बीजक|कैश मेमो|बीजक|टैक्स इनवॉइस
hi No नंबर|नं|संख्या|क्रमांक
hi Order ऑर्डर नंबर|ऑर्डर|ऑर्डर नं|टोकन|टोकन नंबर
hi Other टेबल|टेबल नंबर|टेबल नं|कैशियर|वेटर|ग्राहक|फोन|फ़ोन|मोबाइल|मोबाइल नंबर|दूरभाष|शाखा|जीएसटीआईएन|जीएसटी नंबर|जीएसटी नं|काउंटर|ग्राहक का नाम
hi Date तारीख|दिनांक|समय|तिथि|बिल दिनांक
hi Copy प्रतिलिपि|डुप्लिकेट|दूसरी प्रति
hi Refund वापसी|धनवापसी|रिफंड|रद्द|क्रेडिट नोट
hi Origin मूल बिल|मूल बिल नंबर|मूल रसीद
hi Policy बिका हुआ|नहीं होगा|दिन के अंदर|बदला|वापस नहीं|बिका माल|नहीं
hi Report रिपोर्ट|दैनिक रिपोर्ट|दिन का अंत|कुल बिक्री|शुद्ध बिक्री|बिलों की संख्या|प्रारंभिक शेष
hi Kitchen रसोई|किचन|किचन ऑर्डर
hi PreBill अनुमान|कोटेशन|कच्चा बिल|अवैतनिक
ru Grand итого к оплате|к оплате|всего к оплате|сумма к оплате|итого по чеку|итоговая сумма|итого с ндс|общая сумма|общий итог|итог к оплате|сумма чека|итого сумма
ru Total итого|итог|всего|сумма итого|итого руб
ru Amount сумма|стоимость
ru Sub подытог|промежуточный итог|итого без скидки|сумма без скидки|сумма без ндс|без ндс|итого без ндс|подитог|всего без скидки|сумма товаров|стоимость товаров
ru Tax ндс|сумма ндс|налог|налоги|итого ндс|нсп|сумма ндс чека|сумма ндс по чеку
ru Discount скидка|скидки|сумма скидки|итого скидка|ваша скидка|экономия|вы сэкономили|скидка по чеку|ваша экономия
ru Service обслуживание|доставка|чаевые|сервисный сбор|плата за обслуживание|упаковка|сервис
ru Round округление|округл|округление чека
ru Paid получено|оплачено|оплата|внесено|принято|предоплата|получено от покупателя|уплачено|сбп|аванс
ru Cash наличными|наличные|наличными получено|нал|наличн
ru Card безналичными|картой|карта|банковской картой|безналичный|электронными|безнал|безналичные|плат картой|банковская карта|плат карта|мир
ru Change сдача|сдача наличными
ru Balance остаток|баланс
ru Debt долг
ru Points баллы|бонусы|начислено баллов|начислено бонусов|списано бонусов|баллов|бонусов|баланс баллов
ru Qty кол во|количество|товаров|позиций|количество товаров|всего позиций|всего товаров|кол|шт|кол во товаров|гостей|кол во гостей|итого позиций|единиц
ru Item наименование|цена|товар|название|блюдо|ед
ru Incl в т ч|в том числе|в тч|с учетом|включая|включено|со скидкой|с ндс|с учетом скидки|с
ru Excl без|до скидки|до
ru InvoiceNo чек no|номер чека|чек номер|кассовый чек no|счет no|номер счета|счет фактура no|накладная no|товарный чек no|чек|no чека|счет номер
ru ReceiptNo документ no|номер документа|док no|квитанция no|квитанция|фд no|фд|документ|n док|ф д|no фд|номер фд
ru SerialNo операция no|номер операции|транзакция|no операции
ru InvoiceWord кассовый чек|товарный чек|счет|кассовый чек приход
ru No номер
ru Order заказ no|заказ|номер заказа
ru Other стол|стол no|официант|кассир|касса|касса no|смена|смена no|инн|кпп|огрн|огрнип|зн ккт|рн ккт|фн|фпд|фп|ф п|ккт|зн|рн|фн no|телефон|тел|клиент|магазин|терминал|код авторизации|эл адр отправителя|место расчетов|адрес|оператор|продавец|сайт фнс|сно|менеджер|зал|карта лояльности|бонусная карта|карта клиента|дисконтная карта
ru Date дата|время|дата время|дата и время|дата чека|открыт|закрыт
ru PrintTime напечатан|дата печати|время печати|распечатан
ru CustomerCopy экземпляр клиента|копия покупателя
ru Copy копия|дубликат|повтор|копия чека|повторная печать
ru Refund возврат|возврат прихода|возврат товара|аннулирован|аннулирование|чек возврата|отмена|сторно|отменен|возвратный чек
ru Slip одобрено|операция одобрена|экземпляр магазина|экземпляр торговца|код авторизации одобрено
ru Origin исходный чек|чек продажи|чек основание|исходный документ
ru Policy обмен|обмен и возврат|в течение|дней|подлежит|при наличии|возврату и обмену|не подлежит|сохраняйте|спасибо
ru Report z отчет|x отчет|отчет|отчет о закрытии смены|закрытие смены|открытие смены|отчет об открытии смены|суточный отчет|отчет кассира|снятие кассы|инкассация|внесение|количество чеков|чеков продаж|выручка|наличные в кассе|необнуляемая сумма|сменный итог|итого продаж|остаток в кассе
ru Kitchen кухня|бар заказ|заказ на кухню|марка|кухонный чек
ru PreBill предчек|пречек|предварительный счет|не оплачен|гостевой счет|счет гостя|накладная|коммерческое предложение|пред чек|не является чеком|не является кассовым чеком|нефискальный|нефискальный документ|не чек
";

    /// <summary>
    /// Phrases that are common words of other languages: each counts only on a page that also shows a phrase of its own
    /// language and of no other one.
    /// </summary>
    public const string Shy = @"
en n|w|w o|s t|ex|if|food|beverage|r no
de bar|ec|retour|vor|uhr|fn|che|uid|offen|aktion|markt|ep|posten|artikel|personen|giro|kasse|bon|auftrag|punkte|ohne|gast|zeit|versand|saldo|telefon
tr top|ad|ind|kart|kalan|masa|kasa|kredi|birim|v d|vd|servis|sodexo|rapor|telefon|personel
fr base|note|table n|le|if|rc|ice|mf|double|sous|sans|dont|donné|client|salle|taux|avoir|addition|hors|frais|règle|magasin|hôte|prix|pu|rcs|ape|conserver|s t|facture n|cuisine
es inc|con|sin|cc|c c|cp|c p|cel|ced|local|serie|ud|uds|entrega|solo|rango|corte|cierre|pago|antes|cuota|desc|código|orden|cae|vuelta|sala|tique|monto|serv|ajuste|deuda|válido|días|saldo|detalle|concepto|plazo|gravado|exento|comprobante|consecutivo|cliente|cuenta|nota no|caja|cheque|copia|cambios|cocina
pt com|sem|fs|ft|un|ie|i e|im|cod|venda|copa|conta|fecho|soma|senha|caixa|loja|data|iss|sat no|coo|ccf|até|dias|arred|portes|pagos|série|talão|prazo|peças|desc|pago|saldo|documento|produto|cliente|hora|original|mesa|pedido
it tot|ora|via|rt|rea|prima|conto|bolla|reso|carta|cassa|entro|parziale|colli|p i|c f|pz|servizio|coperti|turno|ddt|azzeramento|data|cliente|copia|presentare|storno|proforma|telefono|cucina
id jam|masa|hari|sisa|kad|mesin|batal|dana|ovo|baki|bil|hp|nib|nota|cukai|toko|bayar|rekap|tukar|waktu|kedai|transfer|servis|jml|barang|harga|kembali
fa ش|فی|کارت|کالا|نقد|روز|بقیه|همراه|موقت|مشتری|زمان|رند|سرویس|جمع|پیک|بدهی|مانده|شرح|ظرف|میز|مبلغ کل
ur کل|بل|واپس|واپسی|وصول|دن|شے|نقل|تبدیل|میزان|ریٹ|بقایا|نرخ|تفصیل|بچت|نقد|تعداد|قیمت|وقت|مقدار
ku ژ|کۆ|بڕ|باج|درا|کۆی|کات|لق|باقی|گشتی|جۆر|نرخ|ماوە|دانە|دراو|قەرز|ڕۆژ|مێز|کاش
ru с|до|ед|рн|зн|фп|мир|нал|фд|фн|кол|марка|повтор|стол|зал|сно|открыт|закрыт
hi नाम|दर|जमा|कर|नग|भाव
";

    /// <summary>
    /// Everyday words one letter away from a word that stops a slip («كمامة طبية» and «طلبية»). On a picture they are themselves, never its
    /// misreading. Found by reading the 23,000 commonest Arabic and English words as products.
    /// </summary>
    public const string Innocent = "الطبية|الملكية|الطلبة|طبية|تسعى|تسير|استعداد|السلبية|ملكية|التدريس|سلبية|الإبداع|محدود|قلبية|أرجاء|طلبة|موقعه|وقته|موته|الاستعداد|تدريس|إبداع|الطلابية|طلبه|تلبية|موقفه|والإبداع|القلبية|الموقعة|الابداع|المحدود|موقعة|الإيقاع|مستر|الاستبداد|quite|review|davis|informed|reporter|craft|devil|كرافت|kraft";
}
