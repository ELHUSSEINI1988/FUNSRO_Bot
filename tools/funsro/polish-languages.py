"""Normalize legacy RSL prefixes and multiline values; explicit reviewed translations."""
from pathlib import Path
import runpy
parse = runpy.run_path(str(Path(__file__).with_name('localization-audit.py')))['parse']
root = Path(__file__).resolve().parents[2]
translations = {
'APIServerError':'الحساب غير مفعّل أو ما زال قيد التفعيل. أكمل التفعيل من الموقع ثم حاول مجددًا.',
'TooManyAttempts':'حُظر الحساب مؤقتًا بسبب كثرة محاولات تسجيل الدخول.',
'EnterCharNameForBuffing':'أدخل اسم الشخصية لإضافتها إلى قائمة مهارات التعزيز.',
'checkShardFatigue':'إجهاد الشخصية','label19':'دقيقة','ReturnToTownAndDC':'العودة إلى المدينة ثم قطع الاتصال بالخادم.',
'FatigueBotIsNotRunning':'أُلغيت العودة إلى المدينة لأن البوت متوقف.','FatigueTimeExceeded':'انتهت مدة الإجهاد المسموح بها.',
'buttonRun':'تشغيل','groupStatPoints':'نقاط الخصائص','checkIncInt':'زيادة الذكاء INT','checkIncStr':'زيادة القوة STR',
'checkIncBotStopped':'الزيادة أثناء توقف البوت','checkUseSkillsInOrder':'استخدام المهارات بالترتيب',
'checkCastBuffsBetweenAttacks':'مهارات التعزيز بين الهجمات','checkUseDefaultAttack':'هجوم عادي عند غياب مهارة متاحة',
'checkUseTeleportSkill':'مهارة الانتقال:','grpMasteryUpdate':'تطوير التخصص','checkLearnMasteryBotStopped':'التطوير أثناء توقف البوت',
'checkLearnMastery':'التخصص','label4':'الفارق','groupAdvancedSetup':'إعدادات متقدمة','checkWarlockMode':'تغيير الهدف بعد تأثيرَي ضرر مستمر',
'btnRemoveAttackSkill':'×','btnRemoveBuffSkill':'×','groupBoxAutomatedResurrection':'الإحياء التلقائي','groupBoxAdvancedBuff':'إعدادات التعزيز المتقدمة',
}
training_ar = {
'checkUseSpeedDrug':'دواء السرعة','checkCastBuffs':'تعزيزات','checkUseMount':'امتطاء دابة',
'checkBoxUseReverse':'عودة عكسية','btnBrowse':'استعراض','label4':'مسار العودة:',
'label6':'عند غياب الوحوش القريبة…','radioWalkAround':'التجول','radioCenter':'العودة إلى المركز','btnGetCurrent':'الموقع الحالي',
'label3':'نصف القطر:','label7':'وحوش','checkBerzerkAvoidance':'هجوم وحش يجب تجنبه','checkBerzerkMonsterAmount':'عدد المهاجمين أكبر من',
'checkBerzerkWhenFull':'تفعيل الهيجان عند الامتلاء','groupBoxWalkback':'العودة إلى التدريب','groupBox2':'تجنّب الوحوش',
'groupBoxArea':'منطقة التدريب','groupBoxBerserk':'الهيجان','linkRecord':'[تسجيل المسار]','groupBoxAdvanced':'إعدادات متقدمة',
'checkBoxDimensionPillar':'تجاهل أعمدة الأبعاد','checkAttackWeakerFirst':'عند التجنّب: مهاجمة الأضعف','checkBoxIgnore':'تجاهل',
'prepareExpBaseTrial':'إعداد ExpBase: ‏45ث / 3 أهداف', 'checkAutoRoute':'مسار تلقائي','checkSkipTownNpcs':'تجاوز NPCs المدينة',
'checkBerserkOnMonsterRarity':'الهيجان حسب نوع الوحش','label8':'المنطقة:', 'checkBoxDontFollowMobs':'عدم ملاحقة الوحوش خارج النطاق',
}
extra_en = {'linkRecord':'[Record route]','groupBoxAdvanced':'Advanced','checkBoxDimensionPillar':'Ignore dimension pillars',
'checkAttackWeakerFirst':'Attack weaker monsters when avoiding','checkBoxIgnore':'Ignore','prepareExpBaseTrial':'Prepare ExpBase: 45s / 3 targets',
'checkAutoRoute':'Automatic route','checkSkipTownNpcs':'Skip town NPCs','checkBerserkOnMonsterRarity':'Berserk by monster type',
'label8':'Region:','checkBoxDontFollowMobs':'Do not follow monsters outside the area'}
aliases = {'groupBox1':'groupBoxArea','groupBox3':'groupBoxWalkback','groupBox4':'groupBoxBerserk','groupBoxIgnores':'groupBoxAdvanced'}
arabic_values = {
'Alchemy':'تطوير المعدات','General':'عام','Items':'الأدوات','Inventory':'الحقيبة','Protection':'الحماية','Skills':'المهارات','Statistics':'الإحصاءات','Party':'الفريق','Map':'الخريطة','Log':'السجل','الشات':'المحادثة',
'Stop if 0 lucky powder':'التوقف عند نفاد مسحوق الحظ','Use steady stones':'استخدام أحجار الثبات','Use astral stones':'استخدام الأحجار النجمية',
'Elixir:':'الإكسير:','Use immortal stones':'استخدام أحجار الخلود','Use lucky stones':'استخدام أحجار الحظ','Max enhancement:':'أقصى تطوير:',
'Stats':'الخصائص','Blues':'الخصائص السحرية','Enhance (+)':'التطوير (+)','Always pickup blue items':'التقاط الأدوات ذات الخصائص السحرية دائمًا',
'Pickup quest items':'التقاط أدوات المهام','Pickup all equip items':'التقاط جميع المعدات','Pickup everything':'التقاط كل شيء','Options':'الخيارات',
'Europe':'أوروبية','China':'صينية','Female':'أنثى','Quest':'المهام','Coins':'العملات','Degree':'الدرجة','Print (Sox)':'معدات نادرة (SOX)',
'Clothes':'ملابس','Light':'دروع خفيفة','Heavy':'دروع ثقيلة','Shoulder':'الكتف','Chest':'الصدر','Boots':'الأحذية','Hands':'القفازات',
'Rings':'الخواتم','Earrings':'الأقراط','Necklace':'القلادة','Blade':'النصل','Sword':'السيف','Spear':'الرمح','Glaive':'الرمح العريض',
'Staff':'العصا','Crossbow':'القوس النشاب','Dagger':'الخنجر','Shield':'الدرع','Auto summon growth & fellow pet':'استدعاء المرافق القتالي تلقائيًا',
'Health / Mana recovery':'استعادة HP وMP','Recovery - Pet':'استعادة المرافق','Attacks':'الهجمات','Buffs':'مهارات التعزيز','Active buffs':'التعزيزات النشطة',
'Imbue:':'تعزيز السلاح:','Buffing المهارات':'مهارات التعزيز','Prognosis':'التوقعات','Free Slots:':'الخانات الفارغة:',
'Item auto share':'مشاركة الأدوات تلقائيًا','EXP Auto share':'مشاركة الخبرة تلقائيًا','Whisper':'رسالة خاصة','Auto Party':'الفريق التلقائي',
'Party Matching':'البحث عن فريق','Buffing':'التعزيز','Auto Reform':'إعادة تشكيل الفريق تلقائيًا','Auto Accept':'القبول التلقائي',
'Item Auto Share':'مشاركة الأدوات تلقائيًا','Exp Auto Share':'مشاركة الخبرة تلقائيًا','Thief Union':'اتحاد اللصوص','Trade Union':'اتحاد التجار',
'Hunting':'الصيد','Config':'الإعدادات','Title':'العنوان','Party Type':'نوع الفريق','Level Restrict':'حدود المستوى','Party Objective':'هدف الفريق',
'Cancel':'إلغاء','Accept':'قبول','Formed party changed #{0}':'تغيّر الفريق المُشكّل رقم {0}','Formed party matching entry #{0}':'أُنشئ إعلان الفريق رقم {0}',
'Type:':'النوع:','قبول ress التلقائي':'قبول الإحياء تلقائيًا','مهاره Ress:':'مهارة الإحياء:',
'يلقي buffs  أثناء المشي إلى الوراء':'التعزيز أثناء العودة للتدريب','يلقي buffs في المدن':'التعزيز داخل المدن','تكوين buff متقدم':'إعدادات التعزيز المتقدمة',
'قد تعلمت [{0}] مهارة جديدة':'تم تعلّم المهارة [{0}].','تمت ترقيته [{0}] مهارة جديدة':'تم تطوير المهارة [{0}].',
}
for folder in sorted((root/'Build/Data/Languages').iterdir()):
    if not folder.is_dir() or not (folder/'en_US.rsl').exists(): continue
    en, ar = parse(folder/'en_US.rsl'), parse(folder/'ar_AR.rsl')
    if folder.name=='FunSro.Training':
        def normalize(pack):
            out={}
            for k,v in pack.items():
                k=k.replace('FunSro.Default.','FunSro.Training.')
                if k.rsplit('.',1)[-1] in aliases: k=k.rsplit('.',1)[0]+'.'+aliases[k.rsplit('.',1)[-1]]
                out[k]=v
            return out
        en,ar=normalize(en),normalize(ar)
    for key in ar.keys()-en.keys():
        short=key.rsplit('.',1)[-1]
        en[key]=extra_en.get(short, short)
    for key in en.keys()-ar.keys():
        short=key.rsplit('.',1)[-1]
        if folder.name=='FunSro.Training': ar[key]=training_ar.get(short,en[key])
        else: ar[key]=translations.get(key,translations.get(short,en[key]))
    if folder.name=='FunSro.Training':
        for k in ar:
            short=k.rsplit('.',1)[-1]
            if short in training_ar: ar[k]=training_ar[short]
        for short,text in extra_en.items():
            key='FunSro.Training.Main.GroupBox.'+short
            if short in ('groupBoxAdvanced',): key='FunSro.Training.Main.'+short
            en[key]=text; ar[key]=training_ar[short]
        en['LoadingTownScript']='Loading town route [{0}]…'; ar['LoadingTownScript']='جارٍ تحميل مسار المدينة [{0}]…'
        en['LoadingWalkScript']='Loading training route [{0}]…'; ar['LoadingWalkScript']='جارٍ تحميل مسار التدريب [{0}]…'
        ar['ConfigureTrainingAreaBeforeStartBot']='حدّد منطقة التدريب قبل بدء البوت.'
    if folder.name=='FunSro':
        en['DefaultConfiguration']='Default'; ar['DefaultConfiguration']='الافتراضي'
        en['ProfileCaption']='Profile: {0}'; ar['ProfileCaption']='الملف: {0}'
        en['FunSro.Main.Panel.btnStartStop']='START BOT'; ar['FunSro.Main.Panel.btnStartStop']='بدء التدريب'
        en['FunSro.Main.botsToolStripMenuItem']='Bot modes'; ar['FunSro.Main.botsToolStripMenuItem']='أنماط البوت'
        for key,english,arabic in [('StatusStopped','Bot stopped','التدريب متوقف'),('StatusAttacking','Attacking','هجوم'),('StatusBuffing','Buffing','تعزيز')]: en[key]=english; ar[key]=arabic
        en['FunSro.ExitDialog.labelInfo']='Exit FunSRO Bot?\\nThis will disconnect the character from the game server.'
        ar['FunSro.ExitDialog.labelInfo']='هل تريد إغلاق FunSRO Bot؟\\nسيؤدي ذلك إلى فصل الشخصية عن خادم اللعبة.'
        en['ClientTypeInputDialogContent']='Select the game client type for FunSRO Bot.'
        en['PleaseEnterGame']='Enter the game first.'
        ar.update({'StartBot':'بدء التدريب','StopBot':'إيقاف التدريب','LabelPlayerName':'خارج اللعبة','LabelEntityName':'لا يوجد هدف محدد',
            'StopingBot':'جارٍ إيقاف البوت [{0}]','FunSro.Main.themeToolStripMenuItem':'المظهر','FunSro.Main.aboutToolStripMenuItem':'حول',
            'FunSro.Main.coloredToolStripMenuItem':'اختيار لون','NotifyPleaseSelectProperBotBase':'اختر محرك بوت صالحًا ثم حاول مجددًا.',
            'NotifyPlayerWasNull':'يجب دخول الشخصية إلى اللعبة قبل تشغيل البوت.','Ready':'جاهز','Disconnected':'غير متصل'})
        ar.update({'OpenFileDialogTitle':'اختر ملف تشغيل عميل اللعبة للمتابعة.','ClientTypeInputDialogTitle':'نوع عميل اللعبة',
            'ClientTypeInputDialogContent':'اختر نوع عميل اللعبة المناسب لـFunSRO Bot.','SelectSroDirWarn':'اختر مجلدًا صالحًا لعميل اللعبة.',
            'ClientTypeNotSelected':'لم يُحدّد نوع العميل؛ استُخدم الإعداد الافتراضي.','PleaseEnterGame':'ادخل إلى اللعبة أولًا.'})
    if folder.name=='FunSro.General':
        extras={
          'gbxSoundNotification':('Sound notifications','التنبيهات الصوتية'), 'groupBox5':('Server queue','قائمة انتظار الخادم'),
          'btnSoundSettingSetup':('Sound settings…','إعدادات الصوت…'), 'checkEnableQueueLogs':('Log queue updates','تسجيل حالة الانتظار'),
          'checkAutoHidePendingWindow':('Hide queue window automatically','إخفاء نافذة الانتظار تلقائيًا'),
          'checkEnableQueueNotification':('Notify at queue size','تنبيه عند العدد'),
          'btnShowPending':('Show queue window','نافذة الانتظار'), 'label3':('people remaining','متبقون'),
          'lblWaitAfterDC':('minutes','دقائق'), 'lblLoginDelaySeconds':('seconds','ثوانٍ'),
          'checkWaitAfterDC':('Wait after disconnect','انتظار الانقطاع'),
          'checkEnableLoginDelay':('Delay login','تأخير الدخول'), 'checkCharAutoSelect':('Select character automatically','اختيار الشخصية تلقائيًا'),
          'checkHideClient':('Hide client automatically','إخفاء العميل تلقائيًا'),
          'radioAutoSelectFirst':('Select first character','اختيار الشخصية الأولى'), 'radioAutoSelectHigher':('Select highest level','اختيار أعلى مستوى')}
        for short,(english,arabic) in extras.items():
            parent='FunSro.General.Main.' if short in ('gbxSoundNotification','groupBox5') else 'FunSro.General.Main.GroupBox.'
            if short.startswith(('lbl','checkWait','checkEnableLogin','checkChar','checkHide','radio')): parent+='Panel.'
            en[parent+short]=english; ar[parent+short]=arabic
        en['TooManyAttempts']='This account has been temporarily blocked due to too many login attempts.'
        ar['PendingQueue']='{0} في قائمة انتظار الاتصال… عدد المنتظرين: {1} / {2}'
        ar['MsgBoxClientTypeWarn']='لا يمكن تغيير نوع العميل أثناء وجود الشخصية داخل اللعبة.'
        general_short={'checkBoxBotTrayMinimized':'إخفاء البوت في منطقة الإشعارات عند تصغيره','checkStayConnected':'البقاء متصلًا عند إغلاق العميل المفاجئ',
            'btnClientHideShow':'إظهار العميل','btnStartClient':'تشغيل العميل','btnStartClientless':'تشغيل دون عميل','btnGoClientless':'الانتقال دون عميل',
            'checkUseReturnScroll':'استخدام لفافة العودة','label6':'استخدم هذا الخيار فقط إذا كانت صورة التحقق ثابتة.',
            'label7':'الشخصية:','label4':'الحساب:','groupBox3':'إعدادات العميل','label1':'ملف تشغيل عميل اللعبة:',
            'label2':'عند تعطل العميل، يستمر البوت متصلًا دون نافذة اللعبة.','label8':'إخفاء البوت في منطقة الإشعارات عند تصغير النافذة.'}
        for k in ar:
            if k.startswith('FunSro.General.Main.') and k.rsplit('.',1)[-1] in general_short: ar[k]=general_short[k.rsplit('.',1)[-1]]
        for k in ar: ar[k]=ar[k].replace('الكلينت','العميل').replace('كلينت','عميل').replace('إسم ','اسم ')
    if folder.name=='FunSro.Statistics':
        for k in en:
            if k.endswith('.Kills') or k=='Calculators.Kills.Label': en[k]='Targets defeated'; ar[k]='الأهداف المهزومة'
            if k.endswith('.KillsPerHour') or k=='Calculators.KillsPerHour.Label': en[k]='Targets defeated / hour'; ar[k]='الأهداف المهزومة / ساعة'
        en['Calculators.PlayerKillsCredited.Label']='Player kills credited';ar['Calculators.PlayerKillsCredited.Label']='قتلات منسوبة للشخصية'
    if folder.name=='FunSro.Protection':
        for suffix,english,arabic in [
          ('groupFatigueAction','When training time ends','عند انتهاء وقت التدريب'),
          ('GroupBox.checkStopOnFatigueBlack','Stop and return to town','إيقاف البوت والعودة للمدينة'),
          ('GroupBox.checkSwitchConfigurationOnFatigueBlack','Switch configuration','تبديل الإعداد'),
          ('GroupBox.checkStopBotOnReturnToTown','Stop after returning to town','التوقف عند الوصول إلى المدينة')]:
            en['FunSro.Protection.Main.'+suffix]=english; ar['FunSro.Protection.Main.'+suffix]=arabic
        for short,arabic in {'checkUseUniversalPills':'استخدام حبوب إزالة التأثيرات *','checkUseVigorMP':'استخدام جرعات الطاقة عند انخفاض MP',
          'checkUseVigorHP':'استخدام جرعات الطاقة عند انخفاض HP','checkUseAbnormalStatePotion':'جرعات إزالة الحالة السلبية *',
          'checkReviveAttackPet':'إحياء المرافق القتالي'}.items(): ar['FunSro.Protection.Main.GroupBox.'+short]=arabic
    if folder.name=='FunSro.Map':
        en['NotConnected']='Character is not connected'; ar['NotConnected']='الشخصية غير متصلة'
    for pack in (en,ar):
        for k in pack:
            if k not in ('Copyright','Authors'): pack[k]=pack[k].replace('exit FunSro','exit FunSRO Bot').replace('for FunSro','for FunSRO Bot')
    for k in ar:
        ar[k]=arabic_values.get(ar[k],ar[k])
        for old,new in [('إختيار','اختيار'),('ايقاف','إيقاف'),('اذا ','إذا '),('اولا','أولًا'),('ثوانى','ثوانٍ'),('الحرف','الشخصية'),('كلاينت','عميل')]: ar[k]=ar[k].replace(old,new)
    for lang,pack in [('en_US',en),('ar_AR',ar)]:
        (folder/(lang+'.rsl')).write_text(''.join(f'{k}="{v}"\n' for k,v in pack.items()),encoding='utf-8')
