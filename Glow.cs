using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Shapes;
using Path=System.IO.Path;

class Keyboard:IDisposable {
 [DllImport("kernel32",CharSet=CharSet.Unicode)]static extern SafeFileHandle CreateFile(string path,uint access,int share,IntPtr security,int mode,int flags,IntPtr template);
 [DllImport("hid")]static extern bool HidD_GetProductString(SafeFileHandle h,byte[] buf,int size);
 [DllImport("hid")]static extern bool HidD_SetFeature(SafeFileHandle h,byte[] data,int size);
 [DllImport("hid")]static extern bool HidD_GetFeature(SafeFileHandle h,[Out]byte[] data,int size);
 [DllImport("hid")]static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr ptr);
 [DllImport("hid")]static extern bool HidD_FreePreparsedData(IntPtr ptr);
 [DllImport("hid")]static extern int HidP_GetCaps(IntPtr ptr,[Out]ushort[] caps);
 SafeFileHandle dev;
 [DllImport("hid")]static extern int HidP_GetValueCaps(int type,[Out]byte[] buf,ref ushort count,IntPtr p);
 public class Unit {
  public string path,model,id;
  public bool Known {get{return id=="E40F"&&model=="RSQ-20062";}}
  public string Token {get{using(var hash=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(path+model)),0,8).Replace("-","");}}
  public override string ToString(){return model+"  ·  342D:"+id+"  ·  "+Token.Substring(0,4);}
 }
 static SafeFileHandle Open(string path,uint access){return CreateFile(path,access,3,IntPtr.Zero,3,0,IntPtr.Zero);}
 static string Inspect(SafeFileHandle h){
  if(h.IsInvalid)return null;
  var b=new byte[256];IntPtr p;
  if(!HidD_GetProductString(h,b,256)||!HidD_GetPreparsedData(h,out p))return null;
  try{
   var caps=new ushort[32];ushort count=32;var fields=new byte[72*count];
   if(HidP_GetCaps(p,caps)!=0x110000||caps[0]!=1||caps[1]!=65281||caps[4]!=256||
      HidP_GetValueCaps(2,fields,ref count,p)!=0x110000||count!=1||fields[2]!=7||
      BitConverter.ToUInt16(fields,18)!=8||BitConverter.ToUInt16(fields,20)!=255)return null;
   return Encoding.Unicode.GetString(b).TrimEnd('\0');
  }finally{HidD_FreePreparsedData(p);}
 }
 public static Unit[] Scan(){
  var list=new System.Collections.Generic.List<Unit>();
  using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceClasses\{4d1e55b2-f16f-11cf-88cb-001111000030}")){
   var all=key.GetSubKeyNames();
   foreach(string name in all){
    var m=System.Text.RegularExpressions.Regex.Match(name,@"^##\?#HID#VID_342D&PID_([0-9A-F]{4})&MI_02#",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    if(!m.Success)continue;
    string id=m.Groups[1].Value.ToUpperInvariant(),path=@"\\?\"+name.Substring(4);
    using(var h=Open(path,0)){
     var model=Inspect(h);if(String.IsNullOrWhiteSpace(model))continue;
     if(!all.Any(a=>a.StartsWith(@"##?#HID#VID_342D&PID_"+id+"&MI_00#",StringComparison.OrdinalIgnoreCase)&&IsKeyboard(@"\\?\"+a.Substring(4))))continue;
     list.Add(new Unit{path=path,id=id,model=model});
    }
   }
  }
  return list.OrderByDescending(x=>x.Known).ThenBy(x=>x.Token).ToArray();
 }
 static bool IsKeyboard(string path){
  using(var h=Open(path,0)){
   IntPtr p;if(h.IsInvalid||!HidD_GetPreparsedData(h,out p))return false;
   try{var c=new ushort[32];return HidP_GetCaps(p,c)==0x110000&&c[1]==1&&c[0]==6;}
   finally{HidD_FreePreparsedData(p);}
  }
 }
 public Keyboard(Unit u){
  if(u==null)throw new Exception("Выберите клавиатуру.");
  dev=Open(u.path,0xc0000000);
  if(Inspect(dev)!=u.model){dev.Dispose();throw new Exception("Устройство недоступно. Проверьте USB и нажмите «Обновить».");}
 }
 public byte[][] Profiles(){
  int a=Active();
  var result=new[]{Read(1),Read(2),Read(3)};
  if(Active()!=a||!Read(a).SequenceEqual(result[a-1]))throw new Exception("Профиль изменился во время проверки. Повторите проверку.");
  return result;
 }
 public void Write(byte[] b){
  var cmd=(byte[])b.Clone();cmd[1]=2;Send(cmd);Thread.Sleep(300);
 }
 public string Probe(string file){
  var before=Profiles();int a=Active();var original=before[a-1];
  if(original[9]>=14)throw new Exception("Для проверки выберите стандартный эффект на клавиатуре.");
  var test=(byte[])original.Clone();int index=10+test[9];
  test[index]=(byte)(test[index]>=3?1:4);
  Directory.CreateDirectory(Path.GetDirectoryName(file));
  using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write)){f.Write(original,0,256);f.Flush(true);}
  bool ok=false;
  try{
   Write(test);
   ok=Read(a).SequenceEqual(test)&&Active()==a;
   Thread.Sleep(1000);
  }finally{
   bool restored=false;
   for(int i=0;i<2&&!restored;i++){
    try{
     if(!Read(a).SequenceEqual(original))Write(original);
     var after=Profiles();
     restored=Active()==a&&Enumerable.Range(0,3).All(j=>after[j].SequenceEqual(before[j]));
    }catch{Thread.Sleep(150);}
   }
   if(!restored)throw new Exception("Возврат не подтверждён. Подключите клавиатуру и нажмите «Проверить» для восстановления.");
   File.Delete(file);
  }
  if(!ok)throw new Exception("Изменение не подтверждено. Исходные профили проверены.");
  return "Профиль "+a+"   •   яркость "+original[index]*25+"% → "+test[index]*25+"% → "+original[index]*25+"%. Все профили восстановлены.";
 }
 public void Dispose(){dev.Dispose();}
 public void Send(byte[] b){
 if(b.Length!=256||b[0]!=7||!HidD_SetFeature(dev,b,256))throw new Exception("Ошибка USB. Проверьте подключение и обновите данные.");
 }
 public static byte[] Packet(int cmd,int n){var b=new byte[256];b[0]=7;b[1]=(byte)cmd;b[2]=(byte)n;return b;}
 byte[] Query(int cmd,int n){
 Send(Packet(cmd,n));Thread.Sleep(60);var b=Packet(0,0);
 if(!HidD_GetFeature(dev,b,256)||b[0]!=7||b[1]!=cmd||b[2]<1||b[2]>3||(n!=0&&n!=b[2]))throw new Exception("Не удалось прочитать профиль. Нажмите «Обновить».");
 return b;
 }
 public int Active(){return Query(129,0)[2];}
 public byte[] Read(int n){
 var b=Query(130,n);
 if(b[5]!=104||b[9]>14||Enumerable.Range(0,14).Any(i=>b[10+i]>4||b[24+i]<1||b[24+i]>5||b[38+i]>8))throw new Exception("Неизвестный формат профиля. Запись отключена.");
 return b;
 }
}
class Glow:Window {
 static Brush Paint(string s){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));}
 const string mint="#65F2CA", dim="#A5AEC3", panel="#191E2B", gray="#262E40", white="#F4F7FF";
 StackPanel root=new StackPanel(),body=new StackPanel();
 TextBlock status,device,bv,sv;
 Button apply,restore,multi;
 Button[] profiles=new Button[3],effects=new Button[14],swatches=new Button[8];
 Slider bright,speed;TextBox hex;
 Canvas board=new Canvas{Width=648,Height=211};
 string[] names={"Волна","Цикл цветов","Случайный","Дыхание","След","Статичный","Спираль","Звёзды","Поток","Рябь","Отклик","Разряд","Синусоида","Дождь"};
 string[] colors={"#FF485C","#FF952E","#FFE561","#45F49A","#36CAFF","#586AFF","#BC6BFF","#FFFFFF"};
 int n=1,active,e,mode;byte[] data;bool busy,chosen;string custom;
 string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GskyGlow");
 Keyboard.Unit unit;
 ComboBox devices;Button check;
 bool scanning,verified,compatible;
 string pending{get{return Path.Combine(dir,unit.Token+"-test.bin");}}
 string backup{get{return Path.Combine(dir,unit.Token+"-"+n+".bin");}}
 TextBlock Label(Panel parent,string text,double size,string color,int width=0){
 var t=new TextBlock{Text=text,Foreground=Paint(color),FontSize=size,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};
 if(width>0)t.Width=width;parent.Children.Add(t);return t;
 }
 StackPanel Row(Panel parent,int height){
 var r=new StackPanel{Orientation=Orientation.Horizontal,Height=height};parent.Children.Add(r);return r;
 }
 Button Btn(Panel parent,string title,int w,Action action){
 var b=new Button{Content=title,Width=w,Height=36,Margin=new Thickness(0,0,7,0),FontSize=14,FontWeight=FontWeights.SemiBold,Cursor=System.Windows.Input.Cursors.Hand};
 b.Template=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Name='box' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='2' CornerRadius='8'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#8BA5C5'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='.65'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.42'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
 b.Click+=delegate{action();};StyleBtn(b,false);parent.Children.Add(b);return b;
 }
 void StyleBtn(Button b,bool on){b.Background=Paint(on?mint:gray);b.Foreground=Paint(on?"#0A2725":white);b.BorderBrush=Brushes.Transparent;}
 Slider Range(Panel p,int min){
 var s=new Slider{Minimum=min,Maximum=min+4,Width=210,IsSnapToTickEnabled=true,TickFrequency=1,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
 s.ValueChanged+=delegate{Update();};p.Children.Add(s);return s;
 }
 public Glow(){
 Title="GSKY Glow 2  •  Подсветка клавиатуры";Background=Paint("#10141E");FontFamily=new FontFamily("Segoe UI");
 Width=790;Height=Math.Min(880,SystemParameters.WorkArea.Height-12);MinWidth=520;MinHeight=450;WindowStartupLocation=WindowStartupLocation.CenterScreen;
 Content=new Viewbox{Child=root,Stretch=Stretch.Uniform};root.Width=748;root.Margin=new Thickness(20,12,20,16);
 var top=Row(root,54);Label(top,"GSKY",25,white,72);Label(top,"Glow",25,mint,124);
 device=Label(top,"",14,mint,422);Btn(top,"↻  Обновить",122,Scan);
 var line=Row(root,44);Label(line,"Клавиатура",15,dim,126);
 devices=new ComboBox{Width=421,Height=33,FontSize=15,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
 line.Children.Add(devices);devices.SelectionChanged+=delegate{if(!scanning)Connect();};
 check=Btn(line,"Проверить",185,Check);
 var pr=Row(root,53);Label(pr,"Профиль",15,dim,126);
 for(int i=0;i<3;i++){int j=i;profiles[i]=Btn(pr,"",198,()=>Load(j+1));}
 var box=new Border{Background=Paint(panel),CornerRadius=new CornerRadius(14),Child=board,Height=225,Margin=new Thickness(0,8,7,4)};
 root.Children.Add(box);root.Children.Add(body);
 Label(Row(body,39),"Эффект подсветки",17,white);
 for(int i=0;i<14;i++){int j=i;if(i%7==0)pr=Row(body,43);effects[i]=Btn(pr,names[i],100,()=>SelectEffect(j));}
 var opts=Row(body,66);Label(opts,"Яркость",15,white,82);bright=Range(opts,0);bv=Label(opts,"",14,mint,94);
 Label(opts,"Скорость",15,white,85);speed=Range(opts,1);sv=Label(opts,"",14,mint,60);
 var palette=Row(body,48);Label(palette,"Цвет",15,white,78);
 for(int i=0;i<8;i++){int j=i;var b=swatches[i]=Btn(palette,"",37,()=>SetColor(colors[j]));b.Background=Paint(colors[i]);}
 hex=new TextBox{Width=106,FontSize=15,MaxLength=7,Padding=new Thickness(8,6,0,6),Foreground=Paint(white),Background=Paint(gray),BorderThickness=new Thickness(0),VerticalAlignment=VerticalAlignment.Center};
 palette.Children.Add(hex);hex.TextChanged+=delegate{if(!busy){mode=0;chosen=true;custom=hex.Text;Update();}};
 Btn(palette,"Выбрать…",96,Pick).Margin=new Thickness(7,0,7,0);
 multi=Btn(palette,"Радуга",95,()=>{mode=mode==8?0:8;chosen=true;custom=hex.Text;Update();});
 Label(Row(body,36),"Предпросмотр приблизительный. Выбор цвета меняет общую палитру профиля.",13,dim);
 var foot=Row(body,60);
 restore=Btn(foot,"Вернуть предыдущие",192,Restore);
 Btn(foot,"Сбросить правки",162,()=>Load(n));
 Label(foot,"",12,dim,147);apply=Btn(foot,"Применить",226,Apply);StyleBtn(apply,true);apply.Height=44;
 status=Label(Row(root,36),"",14,dim);
 Scan();
 }
 void Say(string s,bool err=false){status.Text=s;status.Foreground=Paint(err?"#FF9F98":mint);status.ToolTip=s;}
 void Scan(){
  string last=unit==null?null:unit.Token;
  scanning=true;
  try{
   var list=Keyboard.Scan();devices.ItemsSource=list;
   devices.SelectedItem=list.FirstOrDefault(x=>x.Token==last)??list.FirstOrDefault();
  }finally{scanning=false;}
  Connect();
 }
 void Lock(string reason){
  data=null;compatible=false;body.IsEnabled=false;board.Children.Clear();
  foreach(var b in profiles)b.IsEnabled=false;
  device.Text="●   Запись отключена";device.Foreground=Paint(dim);Say(reason,true);
 }
 void Connect(){
  unit=devices.SelectedItem as Keyboard.Unit;verified=false;check.IsEnabled=unit!=null;
  if(unit==null){Lock("Подходящих USB-клавиатур GSKY не найдено. Подключите устройство и нажмите «Обновить».");return;}
  if(File.Exists(pending)){Lock("Проверка прервана. Нажмите «Проверить» для восстановления.");return;}
  if(!unit.Known){Lock("Похожий интерфейс GSKY. Нажмите «Проверить» для проверки совместимости.");return;}
  try{
   using(var h=new Keyboard(unit))h.Profiles();
   verified=File.Exists(Path.Combine(dir,unit.Token+".verified"));
   compatible=true;Load(0);
  }catch(Exception ex){Lock(ex.Message);}
 }
 void Check(){
  if(unit==null)return;
  bool recovery=File.Exists(pending);
  string msg=recovery?"Восстановить яркость из прерванной проверки?":
    (unit.Known?"":"У этой модели другой USB-код. Поддержка экспериментальная. ")+
    "Проверить три профиля и временно изменить яркость активного профиля? Программа запишет изменение в память клавиатуры и вернёт исходное значение. Не отключайте USB и не меняйте настройки во время проверки. Несохранённые правки будут сброшены.";
  if(MessageBox.Show(this,unit.ToString()+"\n\n"+msg,"Проверка подсветки",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  try{
   string result;
   using(var h=new Keyboard(unit)){
    if(recovery){
     var old=File.ReadAllBytes(pending);
     if(old.Length!=256||old[2]<1||old[2]>3||old[9]>=14||old[10+old[9]]>4)throw new Exception("Некорректная резервная копия.");
     var b=h.Read(old[2]);int pos=10+old[9];
     if(b[pos]!=old[pos]){b[pos]=old[pos];h.Write(b);}
     if(!h.Read(old[2]).SequenceEqual(b))throw new Exception("Яркость не восстановлена. Повторите проверку.");
     File.Delete(pending);Connect();Say("Яркость восстановлена. Для теста нажмите «Проверить».");return;
    }
    if(unit.Known)File.Delete(Path.Combine(dir,unit.Token+".verified"));
    result=h.Probe(pending);
   }
   if(unit.Known)File.WriteAllText(Path.Combine(dir,unit.Token+".verified"),result);
   verified=compatible=true;Load(0);if(data!=null)Say(result);
  }catch(Exception ex){verified=false;Lock(ex.Message);}
 }
 void Load(int profile){
 if(!compatible)return;
 try{using(var h=new Keyboard(unit)){
 active=h.Active();int target=profile==0?active:profile;var b=h.Read(target);n=target;data=b;
 }
 foreach(var button in profiles)button.IsEnabled=true;
 device.Text=verified?"●   Тест яркости пройден":"●   Профили прочитаны   ·   запись не проверена";device.Foreground=Paint(mint);
 for(int i=0;i<3;i++){profiles[i].Content="Профиль "+(i+1)+(active==i+1?"  • активен":"");StyleBtn(profiles[i],i+1==n);}
 body.IsEnabled=true;chosen=false;custom=Palette(0);
 SelectEffect(data[9]);
 Say(e==14?"Пользовательский режим. Выберите один из 14 эффектов.":n==active?"Настройки прочитаны с клавиатуры.":"При применении этот профиль станет активным.");
 }catch(Exception ex){Lock(ex.Message);}
 }
 string Palette(int i){return String.Format("#{0:X2}{1:X2}{2:X2}",data[59+i],data[67+i],data[75+i]);}
 void SelectEffect(int j){
 busy=true;e=j;mode=j==14||j==5?0:chosen?mode:data[38+j];
 hex.Text=mode>0&&mode<8?Palette(mode):custom;
 bright.Value=j==14?4:data[10+j];speed.Value=j==14?3:6-data[24+j];busy=false;Update();
 }
 void SetColor(string c){custom=c;chosen=true;hex.Text=c;mode=0;Update();}
 void Pick(){
 using(var d=new System.Windows.Forms.ColorDialog{FullOpen=true}){
 if(Valid())d.Color=System.Drawing.ColorTranslator.FromHtml(Hex());
 if(d.ShowDialog()==System.Windows.Forms.DialogResult.OK)SetColor(String.Format("#{0:X2}{1:X2}{2:X2}",d.Color.R,d.Color.G,d.Color.B));}
 }
 string Hex(){return "#"+hex.Text.Trim().TrimStart('#').ToUpperInvariant();}
 bool Valid(){return System.Text.RegularExpressions.Regex.IsMatch(Hex(),"^#[0-9A-F]{6}$");}
 byte[] Draft(){
 var b=(byte[])data.Clone();var c=(Color)ColorConverter.ConvertFromString(mode==0?Hex():Palette(0));
 b[9]=(byte)e;b[10+e]=(byte)bright.Value;b[24+e]=(byte)(6-speed.Value);b[38+e]=(byte)mode;
 b[59]=c.R;b[67]=c.G;b[75]=c.B;if(data[9]==14)b[53]=0;return b;
 }
 void Update(){
 if(busy||data==null)return;
 for(int i=0;i<14;i++)StyleBtn(effects[i],i==e);
 bv.Text="   "+bright.Value*25+" %";sv.Text="   "+speed.Value+" / 5";speed.IsEnabled=e!=5;
 multi.IsEnabled=e!=5;StyleBtn(multi,mode==8);
 for(int i=0;i<8;i++)swatches[i].BorderBrush=colors[i]==Hex()&&mode==0?Paint(white):Brushes.Transparent;
 hex.Foreground=Paint(Valid()?white:"#FF8173");restore.IsEnabled=File.Exists(backup);
 apply.Content=n==active?"Применить":"Применить и включить";
 apply.IsEnabled=e<14&&Valid()&&(n!=active||!data.SequenceEqual(Draft()));
 Draw();
 }
 void Draw(){
 board.Children.Clear();
 string[] rows={"1 0 1 1 1 1 .5 1 1 1 1 .5 1 1 1 1","1 1 1 1 1 1 1 1 1 1 1 1 1 2","1.5 1 1 1 1 1 1 1 1 1 1 1 1 1.5","1.75 1 1 1 1 1 1 1 1 1 1 1 2.25","2.25 1 1 1 1 1 1 1 1 1 1 2.75","1.25 1.25 1.25 6.25 1.25 1.25 1.25 1.25"};
 for(int y=0;y<6;y++){
 double x=0;
 foreach(string s in rows[y].Split(' ')){
 double w=double.Parse(s,System.Globalization.CultureInfo.InvariantCulture);if(w==0)w=1;else if(w>=1)Key(x,y,w);x+=w;
 }
 for(int j=0;j<3;j++)if(y<3||y==5||(y==4&&j==1))Key(15.45+j,y,1);
 }
 }
 void Key(double x,int y,double w){
 string[] rainbow={"#FF466E","#FF8050","#FFDF64","#95FF82","#35ECAF","#33D6FF","#6E89FF","#A575FF","#F066E9"};
 string c=mode==8?rainbow[(int)(x*.47+y*.46)%9]:Valid()?Hex():white;
 var color=(Color)ColorConverter.ConvertFromString(c);
 double k=bright.Value/4;
 var rect=new Rectangle{Width=w*35-5,Height=27,RadiusX=5,RadiusY=5,Stroke=new SolidColorBrush(Color.FromArgb((byte)(45+210*k),color.R,color.G,color.B)),StrokeThickness=1.5,Fill=new SolidColorBrush(Color.FromArgb((byte)(90*k),color.R,color.G,color.B))};
 Canvas.SetLeft(rect,x*35+4);Canvas.SetTop(rect,4+y*33+(y>0?9:0));board.Children.Add(rect);
 }
 void Restore(){
 try{
 var b=File.ReadAllBytes(backup);
 if(b.Length!=256||b[2]!=n||b[9]>14)throw new Exception("Повреждена копия профиля.");
 var d=(byte[])data.Clone();foreach(int i in Enumerable.Range(9,43).Concat(new[]{53,59,67,75}))d[i]=b[i];
 if(Enumerable.Range(0,14).Any(i=>d[10+i]>4||d[24+i]<1||d[24+i]>5||d[38+i]>8)||d[53]>5)throw new Exception("Некорректная копия.");
 if(MessageBox.Show("Восстановить предыдущую подсветку профиля "+n+" и сделать его активным?","GSKY Glow",MessageBoxButton.YesNo)==MessageBoxResult.Yes)Commit(d);
 }catch(Exception ex){Say(ex.Message,true);}
 }
 void Apply(){if(apply.IsEnabled)Commit(Draft());}
 void Commit(byte[] d){
 if(!compatible||unit==null||File.Exists(pending))return;
 try{
 using(var h=new Keyboard(unit)){
 if(h.Active()!=active||!data.SequenceEqual(h.Read(n)))throw new Exception("Профиль изменился. Нажмите «Обновить» и повторите настройку.");
 if(!data.SequenceEqual(d)){
 Directory.CreateDirectory(dir);File.WriteAllBytes(backup+".tmp",data);
 if(File.Exists(backup))File.Replace(backup+".tmp",backup,null);else File.Move(backup+".tmp",backup);
 h.Write(d);
 if(!h.Read(n).SequenceEqual(d))throw new Exception("Запись не подтверждена. Обновите данные и проверьте профиль.");
 }
 if(h.Active()!=n){h.Send(Keyboard.Packet(1,n));Thread.Sleep(180);}
 if(h.Active()!=n||!h.Read(n).SequenceEqual(d))throw new Exception("Не удалось подтвердить профиль. Нажмите «Обновить».");
 }
 Load(n);if(data!=null)Say("Профиль "+n+" активен. Настройки проверены на клавиатуре.");
 }catch(Exception ex){verified=false;Lock(ex.Message);}
 }
 void Test(){
 if(data==null)throw new Exception(status.Text);
 var real=unit;
 devices.SelectedIndex=-1;
 if(compatible||body.IsEnabled||check.IsEnabled||data!=null)throw new Exception("No device");
 var other=new Keyboard.Unit{path=real.path,model="Other keyboard",id="E40F"};
 devices.ItemsSource=new[]{other,real};devices.SelectedItem=other;
 if(compatible||body.IsEnabled||!check.IsEnabled||data!=null||other.Token==real.Token)throw new Exception("Unknown model");
 other.id="E411";other.model=real.model;Connect();
 if(compatible||body.IsEnabled||data!=null)throw new Exception("Other PID");
 Scan();if(data==null||unit.Token!=real.Token)throw new Exception("Reconnect");
 int initial=active;
 for(int i=1;i<=3;i++){
 Load(i);if(data==null||n!=i||active!=initial||!Draft().SequenceEqual(data))throw new Exception("Read "+i);
 for(int j=0;j<14;j++){
 SelectEffect(j);SetColor("#128AF0");bright.Value=2;speed.Value=5;
 var d=Draft();if(d[9]!=j||d[10+j]!=2||d[24+j]!=1||d[59]!=18||d[67]!=138||d[75]!=240||!apply.IsEnabled)throw new Exception("Draft");
 for(int k=0;k<256;k++)if(d[k]!=data[k]&&!new[]{9,10+j,24+j,38+j,59,67,75}.Contains(k))throw new Exception("Unexpected change");
 }
 hex.Text="xx";if(apply.IsEnabled)throw new Exception("HEX");
 }
 Load(0);if(data==null||active!=initial||apply.IsEnabled)throw new Exception("Reload");
 UpdateLayout();var img=new RenderTargetBitmap(790,880,96,96,PixelFormats.Pbgra32);img.Render(this);
 var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));using(var f=File.Create("preview.png"))png.Save(f);
 }
 [STAThread] static int Main(string[] args){
 bool test=args.Contains("--check");
 try{var app=new Application();var w=new Glow();if(test){w.Show();w.Test();w.Close();return 0;}return app.Run(w);}
 catch(Exception ex){if(test)File.WriteAllText("error.txt",ex.ToString());else MessageBox.Show(ex.Message,"GSKY Glow");return 1;}
 }
}
