using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Switch = Microsoft.Maui.Controls.Switch;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ALHProMobile.Controls;
using ALHProMobile.Resources.Styles;
using ALHProMobile.Services;
using Android.Graphics;
using Android.Media;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Controls.Xaml.Internals;
using Microsoft.Maui.Converters;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Views;

/// <summary>
/// 「视频补帧」与「视频超分」两个独立页面的公共基类。
/// 两个页面各自是真实页面类型(<see cref="VideoInterpPage"/> / <see cref="VideoSuperResPage"/>),
/// 独立路由、独立选材列表、独立参数与校验、独立任务状态;本类只共享选片、日志、进度、导出等公共交互,
/// 并沿用原视频页的视觉结构。旧的「视频处理」混合入口(超分+补帧同页、按开关组合)已移除。
/// </summary>
public abstract class VideoJobPageBase : ContentPage
{
	private const double PagePadding = 16.0;

	private const double CardPadding = DesignV2.CardInset;

	private const double CardGap = 12.0;

	private const double CardRadius = 18.0;

	private const double MinRowHeight = 48.0;

	public class VideoItem : INotifyPropertyChanged
	{
		private ImageSource? _thumb;

		private string _status = "待处理";

		private Microsoft.Maui.Graphics.Color _statusColor = DesignV2.TextTertiary;

		private bool _sel;

		public string Path { get; set; } = "";

		public string DisplayName { get; set; } = "";

		public string Name
		{
			get
			{
				if (DisplayName.Length <= 0)
				{
					return Path.Split('/').Last();
				}
				return DisplayName;
			}
		}

		public ImageSource? Thumb
		{
			get
			{
				return _thumb;
			}
			set
			{
				_thumb = value;
				OnChanged("Thumb");
			}
		}

		public string Status
		{
			get
			{
				return _status;
			}
			set
			{
				if (!(_status == value))
				{
					_status = value;
					OnChanged("Status");
				}
			}
		}

		public Microsoft.Maui.Graphics.Color StatusColor
		{
			get
			{
				return _statusColor == DesignV2.TextPrimary ? DesignV2.CurTextPrimary
					: _statusColor == DesignV2.Danger ? DesignV2.CurDanger
					: _statusColor == DesignV2.Warning ? DesignV2.CurWarning
					: DesignV2.CurTextSecondary;
			}
			set
			{
				if (!_statusColor.Equals(value))
				{
					_statusColor = value;
					OnChanged("StatusColor");
				}
			}
		}

		public string? Result { get; set; }

		public bool IsSelected
		{
			get
			{
				return _sel;
			}
			set
			{
				_sel = value;
				OnChanged("IsSelected");
				OnChanged("NameDisplay");
			}
		}

		public string NameDisplay => (_sel ? "▶ " : "") + Name;

		public double DurSec { get; set; }

		public int Width { get; set; }

		public int Height { get; set; }

		public double Fps { get; set; } = 30.0;

		public bool IsVfr { get; set; }

		public event PropertyChangedEventHandler? PropertyChanged;

		internal void RefreshTheme() => OnChanged(nameof(StatusColor));

		private void OnChanged([CallerMemberName] string? name = null)
		{
			this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}
	}

	[CompilerGenerated]
	private sealed class _003CInitializeComponent_003E_anonXamlCDataTemplate_1
	{
		internal object[] parentValues;

		internal VideoJobPageBase root;

		internal NameScope _scope0;

		internal NameScope _scope1;

		internal NameScope _scope2;

		internal NameScope _scope3;

		internal NameScope _scope4;

		internal NameScope _scope5;

		internal NameScope _scope6;

		internal NameScope _scope7;

		internal NameScope _scope8;

		internal NameScope _scope9;

		internal NameScope _scope10;

		internal NameScope _scope11;

		internal NameScope _scope12;

		internal NameScope _scope13;

		internal NameScope _scope14;

		internal NameScope _scope15;

		internal NameScope _scope16;

		internal NameScope _scope17;

		internal NameScope _scope18;

		internal NameScope _scope19;

		internal NameScope _scope20;

		internal NameScope _scope21;

		internal NameScope _scope22;

		internal NameScope _scope23;

		internal NameScope _scope24;

		internal NameScope _scope25;

		internal NameScope _scope26;

		internal NameScope _scope27;

		internal NameScope _scope28;

		internal NameScope _scope29;

		internal NameScope _scope30;

		internal NameScope _scope31;

		internal NameScope _scope32;

		internal NameScope _scope33;

		internal NameScope _scope34;

		internal NameScope _scope35;

		internal NameScope _scope36;

		internal NameScope _scope37;

		internal NameScope _scope38;

		internal NameScope _scope39;

		internal NameScope _scope40;

		internal NameScope _scope41;

		internal NameScope _scope42;

		internal NameScope _scope43;

		internal NameScope _scope44;

		internal NameScope _scope45;

		internal NameScope _scope46;

		internal NameScope _scope47;

		internal NameScope _scope48;

		internal NameScope _scope49;

		internal NameScope _scope50;

		internal NameScope _scope51;

		internal NameScope _scope52;

		internal NameScope _scope53;

		internal NameScope _scope54;

		internal NameScope _scope55;

		internal NameScope _scope56;

		internal NameScope _scope57;

		internal NameScope _scope58;

		internal NameScope _scope59;

		internal NameScope _scope60;

		internal NameScope _scope61;

		internal NameScope _scope62;

		internal NameScope _scope63;

		internal NameScope _scope64;

		internal NameScope _scope65;

		internal NameScope _scope66;

		internal NameScope _scope67;

		internal NameScope _scope68;

		internal NameScope _scope69;

		internal NameScope _scope70;

		internal NameScope _scope71;

		internal NameScope _scope72;

		internal NameScope _scope73;

		internal NameScope _scope74;

		internal NameScope _scope75;

		internal NameScope _scope76;

		internal NameScope _scope77;

		internal NameScope _scope78;

		internal NameScope _scope79;

		internal NameScope _scope80;

		internal NameScope _scope81;

		internal NameScope _scope82;

		internal NameScope _scope83;

		internal NameScope _scope84;

		internal NameScope _scope85;

		internal NameScope _scope86;

		internal NameScope _scope87;

		internal NameScope _scope88;

		internal NameScope _scope89;

		internal NameScope _scope90;

		internal NameScope _scope91;

		internal NameScope _scope92;

		internal NameScope _scope93;

		internal NameScope _scope94;

		internal NameScope _scope95;

		internal NameScope _scope96;

		internal NameScope _scope97;

		internal NameScope _scope98;

		internal NameScope _scope99;

		internal NameScope _scope100;

		internal NameScope _scope101;

		internal NameScope _scope102;

		internal NameScope _scope103;

		internal NameScope _scope104;

		internal NameScope _scope105;

		internal NameScope _scope106;

		internal NameScope _scope107;

		internal NameScope _scope108;

		internal NameScope _scope109;

		internal NameScope _scope110;

		internal NameScope _scope111;

		internal NameScope _scope112;

		internal NameScope _scope113;

		internal NameScope _scope114;

		internal NameScope _scope115;

		internal NameScope _scope116;

		internal NameScope _scope117;

		internal NameScope _scope118;

		internal NameScope _scope119;

		internal NameScope _scope120;

		internal NameScope _scope121;

		internal NameScope _scope122;

		internal NameScope _scope123;

		internal NameScope _scope124;

		internal NameScope _scope125;

		internal NameScope _scope126;

		internal NameScope _scope127;

		internal NameScope _scope128;

		internal NameScope _scope129;

		internal NameScope _scope130;

		internal NameScope _scope131;

		internal NameScope _scope132;

		internal NameScope _scope133;

		internal NameScope _scope134;

		internal NameScope _scope135;

		internal NameScope _scope136;

		internal NameScope _scope137;

		internal NameScope _scope138;

		internal NameScope _scope139;

		internal NameScope _scope140;

		internal NameScope _scope141;

		internal NameScope _scope142;

		internal NameScope _scope143;

		internal NameScope _scope144;

		internal NameScope _scope145;

		internal NameScope _scope146;

		internal NameScope _scope147;

		internal NameScope _scope148;

		internal NameScope _scope149;

		internal NameScope _scope150;

		internal NameScope _scope151;

		internal NameScope _scope152;

		internal NameScope _scope153;

		internal NameScope _scope154;

		internal NameScope _scope155;

		internal NameScope _scope156;

		internal NameScope _scope157;

		internal NameScope _scope158;

		internal NameScope _scope159;

		internal NameScope _scope160;

		internal NameScope _scope161;

		internal NameScope _scope162;

		internal NameScope _scope163;

		internal NameScope _scope164;

		internal NameScope _scope165;

		internal NameScope _scope166;

		internal NameScope _scope167;

		internal NameScope _scope168;

		internal NameScope _scope169;

		internal NameScope _scope170;

		internal NameScope _scope171;

		internal NameScope _scope172;

		internal NameScope _scope173;

		internal NameScope _scope174;

		internal NameScope _scope175;

		internal NameScope _scope176;

		internal NameScope _scope177;

		internal NameScope _scope178;

		internal NameScope _scope179;

		internal NameScope _scope180;

		internal NameScope _scope181;

		internal NameScope _scope182;

		internal NameScope _scope183;

		internal NameScope _scope184;

		internal NameScope _scope185;

		internal NameScope _scope186;

		internal NameScope _scope187;

		internal NameScope _scope188;

		internal NameScope _scope189;

		internal NameScope _scope190;

		internal NameScope _scope191;

		internal NameScope _scope192;

		internal NameScope _scope193;

		internal NameScope _scope194;

		internal NameScope _scope195;

		internal NameScope _scope196;

		internal NameScope _scope197;

		internal NameScope _scope198;

		internal NameScope _scope199;

		internal NameScope _scope200;

		internal NameScope _scope201;

		internal NameScope _scope202;

		internal NameScope _scope203;

		internal NameScope _scope204;

		internal NameScope _scope205;

		internal NameScope _scope206;

		internal NameScope _scope207;

		internal NameScope _scope208;

		internal NameScope _scope209;

		internal NameScope _scope210;

		internal NameScope _scope211;

		internal NameScope _scope212;

		internal NameScope _scope213;

		internal NameScope _scope214;

		internal NameScope _scope215;

		internal NameScope _scope216;

		internal NameScope _scope217;

		internal NameScope _scope218;

		internal NameScope _scope219;

		internal NameScope _scope220;

		internal NameScope _scope221;

		internal NameScope _scope222;

		internal NameScope _scope223;

		internal NameScope _scope224;

		internal NameScope _scope225;

		internal NameScope _scope226;

		internal NameScope _scope227;

		internal NameScope _scope228;

		internal NameScope _scope229;

		internal NameScope _scope230;

		internal NameScope _scope231;

		internal NameScope _scope232;

		internal NameScope _scope233;

		internal NameScope _scope234;

		internal NameScope _scope235;

		internal NameScope _scope236;

		internal NameScope _scope237;

		internal NameScope _scope238;

		internal NameScope _scope239;

		internal NameScope _scope240;

		internal NameScope _scope241;

		internal NameScope _scope242;

		internal NameScope _scope243;

		internal NameScope _scope244;

		internal NameScope _scope245;

		internal NameScope _scope246;

		internal NameScope _scope247;

		internal NameScope _scope248;

		internal NameScope _scope249;

		internal NameScope _scope250;

		internal NameScope _scope251;

		internal NameScope _scope252;

		internal NameScope _scope253;

		internal NameScope _scope254;

		internal NameScope _scope255;

		internal NameScope _scope256;

		internal NameScope _scope257;

		internal NameScope _scope258;

		internal NameScope _scope259;

		internal NameScope _scope260;

		internal NameScope _scope261;

		internal NameScope _scope262;

		internal NameScope _scope263;

		internal NameScope _scope264;

		internal NameScope _scope265;

		internal NameScope _scope266;

		internal NameScope _scope267;

		internal NameScope _scope268;

		internal NameScope _scope269;

		internal NameScope _scope270;

		internal NameScope _scope271;

		internal NameScope _scope272;

		internal NameScope _scope273;

		internal NameScope _scope274;

		internal NameScope _scope275;

		internal NameScope _scope276;

		internal NameScope _scope277;

		internal NameScope _scope278;

		internal NameScope _scope279;

		internal NameScope _scope280;

		internal NameScope _scope281;

		internal NameScope _scope282;

		internal NameScope _scope283;

		internal NameScope _scope284;

		internal NameScope _scope285;

		internal NameScope _scope286;

		internal NameScope _scope287;

		internal NameScope _scope288;

		internal NameScope _scope289;

		internal NameScope _scope290;

		internal NameScope _scope291;

		internal NameScope _scope292;

		internal NameScope _scope293;

		internal NameScope _scope294;

		internal NameScope _scope295;

		internal NameScope _scope296;

		internal NameScope _scope297;

		internal NameScope _scope298;

		internal NameScope _scope299;

		internal NameScope _scope300;

		internal NameScope _scope301;

		internal NameScope _scope302;

		internal NameScope _scope303;

		internal NameScope _scope304;

		internal NameScope _scope305;

		internal NameScope _scope306;

		internal NameScope _scope307;

		internal NameScope _scope308;

		internal NameScope _scope309;

		internal NameScope _scope310;

		internal NameScope _scope311;

		internal NameScope _scope312;

		internal NameScope _scope313;

		internal NameScope _scope314;

		internal NameScope _scope315;

		internal NameScope _scope316;

		internal NameScope _scope317;

		internal NameScope _scope318;

		internal NameScope _scope319;

		internal NameScope _scope320;

		internal NameScope _scope321;

		internal NameScope _scope322;

		internal NameScope _scope323;

		internal NameScope _scope324;

		internal NameScope _scope325;

		internal NameScope _scope326;

		internal NameScope _scope327;

		internal NameScope _scope328;

		internal NameScope _scope329;

		internal NameScope _scope330;

		internal NameScope _scope331;

		internal NameScope _scope332;

		internal NameScope _scope333;

		internal NameScope _scope334;

		internal NameScope _scope335;

		internal NameScope _scope336;

		internal NameScope _scope337;

		internal NameScope _scope338;

		internal NameScope _scope339;

		internal NameScope _scope340;

		internal NameScope _scope341;

		internal NameScope _scope342;

		internal NameScope _scope343;

		internal NameScope _scope344;

		internal NameScope _scope345;

		internal NameScope _scope346;

		internal NameScope _scope347;

		internal NameScope _scope348;

		internal NameScope _scope349;

		internal NameScope _scope350;

		internal NameScope _scope351;

		internal NameScope _scope352;

		internal NameScope _scope353;

		internal NameScope _scope354;

		internal NameScope _scope355;

		internal NameScope _scope356;

		internal NameScope _scope357;

		internal NameScope _scope358;

		internal NameScope _scope359;

		internal NameScope _scope360;

		internal NameScope _scope361;

		internal NameScope _scope362;

		internal NameScope _scope363;

		internal NameScope _scope364;

		internal NameScope _scope365;

		internal NameScope _scope366;

		internal NameScope _scope367;

		internal NameScope _scope368;

		internal NameScope _scope369;

		internal NameScope _scope370;

		internal NameScope _scope371;

		internal NameScope _scope372;

		internal NameScope _scope373;

		internal NameScope _scope374;

		internal NameScope _scope375;

		internal NameScope _scope376;

		internal NameScope _scope377;

		internal NameScope _scope378;

		internal NameScope _scope379;

		internal NameScope _scope380;

		internal NameScope _scope381;

		internal NameScope _scope382;

		internal NameScope _scope383;

		internal NameScope _scope384;

		internal NameScope _scope385;

		internal NameScope _scope386;

		internal NameScope _scope387;

		internal NameScope _scope388;

		internal NameScope _scope389;

		internal NameScope _scope390;

		internal NameScope _scope391;

		internal NameScope _scope392;

		internal NameScope _scope393;

		internal NameScope _scope394;

		internal NameScope _scope395;

		internal NameScope _scope396;

		internal NameScope _scope397;

		internal NameScope _scope398;

		internal NameScope _scope399;

		internal NameScope _scope400;

		internal NameScope _scope401;

		internal NameScope _scope402;

		internal NameScope _scope403;

		internal NameScope _scope404;

		internal NameScope _scope405;

		internal NameScope _scope406;

		internal NameScope _scope407;

		internal NameScope _scope408;

		internal NameScope _scope409;

		internal NameScope _scope410;

		internal NameScope _scope411;

		internal NameScope _scope412;

		internal NameScope _scope413;

		internal NameScope _scope414;

		internal NameScope _scope415;

		internal NameScope _scope416;

		internal NameScope _scope417;

		internal NameScope _scope418;

		internal NameScope _scope419;

		internal NameScope _scope420;

		internal NameScope _scope421;

		internal NameScope _scope422;

		internal NameScope _scope423;

		internal NameScope _scope424;

		internal NameScope _scope425;

		internal NameScope _scope426;

		internal NameScope _scope427;

		internal NameScope _scope428;

		internal NameScope _scope429;

		internal NameScope _scope430;

		internal NameScope _scope431;

		internal NameScope _scope432;

		internal NameScope _scope433;

		internal NameScope _scope434;

		internal NameScope _scope435;

		internal NameScope _scope436;

		internal NameScope _scope437;

		internal NameScope _scope438;

		internal NameScope _scope439;

		internal NameScope _scope440;

		internal NameScope _scope441;

		internal NameScope _scope442;

		internal NameScope _scope443;

		internal NameScope _scope444;

		internal NameScope _scope445;

		internal NameScope _scope446;

		internal NameScope _scope447;

		internal NameScope _scope448;

		internal NameScope _scope449;

		internal NameScope _scope450;

		internal NameScope _scope451;

		internal NameScope _scope452;

		internal NameScope _scope453;

		internal NameScope _scope454;

		internal NameScope _scope455;

		internal NameScope _scope456;

		internal NameScope _scope457;

		internal NameScope _scope458;

		internal NameScope _scope459;

		internal NameScope _scope460;

		internal NameScope _scope461;

		internal NameScope _scope462;

		internal NameScope _scope463;

		internal NameScope _scope464;

		internal NameScope _scope465;

		internal NameScope _scope466;

		internal NameScope _scope467;

		internal NameScope _scope468;

		internal NameScope _scope469;

		internal NameScope _scope470;

		internal NameScope _scope471;

		internal NameScope _scope472;

		internal NameScope _scope473;

		internal NameScope _scope474;

		internal NameScope _scope475;

		internal NameScope _scope476;

		internal NameScope _scope477;

		internal NameScope _scope478;

		internal NameScope _scope479;

		internal NameScope _scope480;

		internal NameScope _scope481;

		internal NameScope _scope482;

		internal NameScope _scope483;

		internal NameScope _scope484;

		internal NameScope _scope485;

		internal NameScope _scope486;

		internal NameScope _scope487;

		internal NameScope _scope488;

		internal NameScope _scope489;

		internal NameScope _scope490;

		internal NameScope _scope491;

		internal NameScope _scope492;

		internal NameScope _scope493;

		internal NameScope _scope494;

		internal NameScope _scope495;

		internal NameScope _scope496;

		internal NameScope _scope497;

		internal NameScope _scope498;

		internal NameScope _scope499;

		internal NameScope _scope500;

		internal NameScope _scope501;

		internal NameScope _scope502;

		internal NameScope _scope503;

		internal NameScope _scope504;

		internal NameScope _scope505;

		internal NameScope _scope506;

		internal NameScope _scope507;

		internal NameScope _scope508;

		internal NameScope _scope509;

		internal NameScope _scope510;

		internal NameScope _scope511;

		internal NameScope _scope512;

		internal NameScope _scope513;

		internal NameScope _scope514;

		internal NameScope _scope515;

		internal NameScope _scope516;

		internal NameScope _scope517;

		internal NameScope _scope518;

		internal NameScope _scope519;

		internal NameScope _scope520;

		internal NameScope _scope521;

		internal NameScope _scope522;

		internal NameScope _scope523;

		internal NameScope _scope524;

		internal NameScope _scope525;

		internal NameScope _scope526;

		internal NameScope _scope527;

		internal NameScope _scope528;

		internal NameScope _scope529;

		internal NameScope _scope530;

		internal NameScope _scope531;

		internal NameScope _scope532;

		internal NameScope _scope533;

		internal NameScope _scope534;

		internal NameScope _scope535;

		internal NameScope _scope536;

		internal NameScope _scope537;

		internal NameScope _scope538;

		internal NameScope _scope539;

		internal NameScope _scope540;

		internal NameScope _scope541;

		internal NameScope _scope542;

		internal NameScope _scope543;

		internal NameScope _scope544;

		internal NameScope _scope545;

		internal NameScope _scope546;

		internal NameScope _scope547;

		internal NameScope _scope548;

		internal NameScope _scope549;

		internal NameScope _scope550;

		internal NameScope _scope551;

		internal NameScope _scope552;

		internal NameScope _scope553;

		internal NameScope _scope554;

		internal NameScope _scope555;

		internal NameScope _scope556;

		internal NameScope _scope557;

		internal NameScope _scope558;

		internal NameScope _scope559;

		internal NameScope _scope560;

		internal NameScope _scope561;

		internal NameScope _scope562;

		internal NameScope _scope563;

		internal NameScope _scope564;

		internal NameScope _scope565;

		internal NameScope _scope566;

		internal NameScope _scope567;

		internal NameScope _scope568;

		internal NameScope _scope569;

		internal NameScope _scope570;

		internal NameScope _scope571;

		internal NameScope _scope572;

		internal NameScope _scope573;

		internal NameScope _scope574;

		internal NameScope _scope575;

		internal NameScope _scope576;

		internal NameScope _scope577;

		internal NameScope _scope578;

		internal NameScope _scope579;

		internal NameScope _scope580;

		internal NameScope _scope581;

		internal NameScope _scope582;

		internal NameScope _scope583;

		internal NameScope _scope584;

		internal NameScope _scope585;

		internal NameScope _scope586;

		internal NameScope _scope587;

		internal NameScope _scope588;

		internal object LoadDataTemplate()
		{
			NameScope nameScope = _scope0;
			NameScope nameScope2 = _scope1;
			NameScope nameScope3 = _scope2;
			NameScope nameScope4 = _scope3;
			NameScope nameScope5 = _scope4;
			NameScope nameScope6 = _scope5;
			NameScope nameScope7 = _scope6;
			NameScope nameScope8 = _scope7;
			NameScope nameScope9 = _scope8;
			NameScope nameScope10 = _scope9;
			NameScope nameScope11 = _scope10;
			NameScope nameScope12 = _scope11;
			NameScope nameScope13 = _scope12;
			NameScope nameScope14 = _scope13;
			NameScope nameScope15 = _scope14;
			NameScope nameScope16 = _scope15;
			NameScope nameScope17 = _scope16;
			NameScope nameScope18 = _scope17;
			NameScope nameScope19 = _scope18;
			NameScope nameScope20 = _scope19;
			NameScope nameScope21 = _scope20;
			NameScope nameScope22 = _scope21;
			NameScope nameScope23 = _scope22;
			NameScope nameScope24 = _scope23;
			NameScope nameScope25 = _scope24;
			NameScope nameScope26 = _scope25;
			NameScope nameScope27 = _scope26;
			NameScope nameScope28 = _scope27;
			NameScope nameScope29 = _scope28;
			NameScope nameScope30 = _scope29;
			NameScope nameScope31 = _scope30;
			NameScope nameScope32 = _scope31;
			NameScope nameScope33 = _scope32;
			NameScope nameScope34 = _scope33;
			NameScope nameScope35 = _scope34;
			NameScope nameScope36 = _scope35;
			NameScope nameScope37 = _scope36;
			NameScope nameScope38 = _scope37;
			NameScope nameScope39 = _scope38;
			NameScope nameScope40 = _scope39;
			NameScope nameScope41 = _scope40;
			NameScope nameScope42 = _scope41;
			NameScope nameScope43 = _scope42;
			NameScope nameScope44 = _scope43;
			NameScope nameScope45 = _scope44;
			NameScope nameScope46 = _scope45;
			NameScope nameScope47 = _scope46;
			NameScope nameScope48 = _scope47;
			NameScope nameScope49 = _scope48;
			NameScope nameScope50 = _scope49;
			NameScope nameScope51 = _scope50;
			NameScope nameScope52 = _scope51;
			NameScope nameScope53 = _scope52;
			NameScope nameScope54 = _scope53;
			NameScope nameScope55 = _scope54;
			NameScope nameScope56 = _scope55;
			NameScope nameScope57 = _scope56;
			NameScope nameScope58 = _scope57;
			NameScope nameScope59 = _scope58;
			NameScope nameScope60 = _scope59;
			NameScope nameScope61 = _scope60;
			NameScope nameScope62 = _scope61;
			NameScope nameScope63 = _scope62;
			NameScope nameScope64 = _scope63;
			NameScope nameScope65 = _scope64;
			NameScope nameScope66 = _scope65;
			NameScope nameScope67 = _scope66;
			NameScope nameScope68 = _scope67;
			NameScope nameScope69 = _scope68;
			NameScope nameScope70 = _scope69;
			NameScope nameScope71 = _scope70;
			NameScope nameScope72 = _scope71;
			NameScope nameScope73 = _scope72;
			NameScope nameScope74 = _scope73;
			NameScope nameScope75 = _scope74;
			NameScope nameScope76 = _scope75;
			NameScope nameScope77 = _scope76;
			NameScope nameScope78 = _scope77;
			NameScope nameScope79 = _scope78;
			NameScope nameScope80 = _scope79;
			NameScope nameScope81 = _scope80;
			NameScope nameScope82 = _scope81;
			NameScope nameScope83 = _scope82;
			NameScope nameScope84 = _scope83;
			NameScope nameScope85 = _scope84;
			NameScope nameScope86 = _scope85;
			NameScope nameScope87 = _scope86;
			NameScope nameScope88 = _scope87;
			NameScope nameScope89 = _scope88;
			NameScope nameScope90 = _scope89;
			NameScope nameScope91 = _scope90;
			NameScope nameScope92 = _scope91;
			NameScope nameScope93 = _scope92;
			NameScope nameScope94 = _scope93;
			NameScope nameScope95 = _scope94;
			NameScope nameScope96 = _scope95;
			NameScope nameScope97 = _scope96;
			NameScope nameScope98 = _scope97;
			NameScope nameScope99 = _scope98;
			NameScope nameScope100 = _scope99;
			NameScope nameScope101 = _scope100;
			NameScope nameScope102 = _scope101;
			NameScope nameScope103 = _scope102;
			NameScope nameScope104 = _scope103;
			NameScope nameScope105 = _scope104;
			NameScope nameScope106 = _scope105;
			NameScope nameScope107 = _scope106;
			NameScope nameScope108 = _scope107;
			NameScope nameScope109 = _scope108;
			NameScope nameScope110 = _scope109;
			NameScope nameScope111 = _scope110;
			NameScope nameScope112 = _scope111;
			NameScope nameScope113 = _scope112;
			NameScope nameScope114 = _scope113;
			NameScope nameScope115 = _scope114;
			NameScope nameScope116 = _scope115;
			NameScope nameScope117 = _scope116;
			NameScope nameScope118 = _scope117;
			NameScope nameScope119 = _scope118;
			NameScope nameScope120 = _scope119;
			NameScope nameScope121 = _scope120;
			NameScope nameScope122 = _scope121;
			NameScope nameScope123 = _scope122;
			NameScope nameScope124 = _scope123;
			NameScope nameScope125 = _scope124;
			NameScope nameScope126 = _scope125;
			NameScope nameScope127 = _scope126;
			NameScope nameScope128 = _scope127;
			NameScope nameScope129 = _scope128;
			NameScope nameScope130 = _scope129;
			NameScope nameScope131 = _scope130;
			NameScope nameScope132 = _scope131;
			NameScope nameScope133 = _scope132;
			NameScope nameScope134 = _scope133;
			NameScope nameScope135 = _scope134;
			NameScope nameScope136 = _scope135;
			NameScope nameScope137 = _scope136;
			NameScope nameScope138 = _scope137;
			NameScope nameScope139 = _scope138;
			NameScope nameScope140 = _scope139;
			NameScope nameScope141 = _scope140;
			NameScope nameScope142 = _scope141;
			NameScope nameScope143 = _scope142;
			NameScope nameScope144 = _scope143;
			NameScope nameScope145 = _scope144;
			NameScope nameScope146 = _scope145;
			NameScope nameScope147 = _scope146;
			NameScope nameScope148 = _scope147;
			NameScope nameScope149 = _scope148;
			NameScope nameScope150 = _scope149;
			NameScope nameScope151 = _scope150;
			NameScope nameScope152 = _scope151;
			NameScope nameScope153 = _scope152;
			NameScope nameScope154 = _scope153;
			NameScope nameScope155 = _scope154;
			NameScope nameScope156 = _scope155;
			NameScope nameScope157 = _scope156;
			NameScope nameScope158 = _scope157;
			NameScope nameScope159 = _scope158;
			NameScope nameScope160 = _scope159;
			NameScope nameScope161 = _scope160;
			NameScope nameScope162 = _scope161;
			NameScope nameScope163 = _scope162;
			NameScope nameScope164 = _scope163;
			NameScope nameScope165 = _scope164;
			NameScope nameScope166 = _scope165;
			NameScope nameScope167 = _scope166;
			NameScope nameScope168 = _scope167;
			NameScope nameScope169 = _scope168;
			NameScope nameScope170 = _scope169;
			NameScope nameScope171 = _scope170;
			NameScope nameScope172 = _scope171;
			NameScope nameScope173 = _scope172;
			NameScope nameScope174 = _scope173;
			NameScope nameScope175 = _scope174;
			NameScope nameScope176 = _scope175;
			NameScope nameScope177 = _scope176;
			NameScope nameScope178 = _scope177;
			NameScope nameScope179 = _scope178;
			NameScope nameScope180 = _scope179;
			NameScope nameScope181 = _scope180;
			NameScope nameScope182 = _scope181;
			NameScope nameScope183 = _scope182;
			NameScope nameScope184 = _scope183;
			NameScope nameScope185 = _scope184;
			NameScope nameScope186 = _scope185;
			NameScope nameScope187 = _scope186;
			NameScope nameScope188 = _scope187;
			NameScope nameScope189 = _scope188;
			NameScope nameScope190 = _scope189;
			NameScope nameScope191 = _scope190;
			NameScope nameScope192 = _scope191;
			NameScope nameScope193 = _scope192;
			NameScope nameScope194 = _scope193;
			NameScope nameScope195 = _scope194;
			NameScope nameScope196 = _scope195;
			NameScope nameScope197 = _scope196;
			NameScope nameScope198 = _scope197;
			NameScope nameScope199 = _scope198;
			NameScope nameScope200 = _scope199;
			NameScope nameScope201 = _scope200;
			NameScope nameScope202 = _scope201;
			NameScope nameScope203 = _scope202;
			NameScope nameScope204 = _scope203;
			NameScope nameScope205 = _scope204;
			NameScope nameScope206 = _scope205;
			NameScope nameScope207 = _scope206;
			NameScope nameScope208 = _scope207;
			NameScope nameScope209 = _scope208;
			NameScope nameScope210 = _scope209;
			NameScope nameScope211 = _scope210;
			NameScope nameScope212 = _scope211;
			NameScope nameScope213 = _scope212;
			NameScope nameScope214 = _scope213;
			NameScope nameScope215 = _scope214;
			NameScope nameScope216 = _scope215;
			NameScope nameScope217 = _scope216;
			NameScope nameScope218 = _scope217;
			NameScope nameScope219 = _scope218;
			NameScope nameScope220 = _scope219;
			NameScope nameScope221 = _scope220;
			NameScope nameScope222 = _scope221;
			NameScope nameScope223 = _scope222;
			NameScope nameScope224 = _scope223;
			NameScope nameScope225 = _scope224;
			NameScope nameScope226 = _scope225;
			NameScope nameScope227 = _scope226;
			NameScope nameScope228 = _scope227;
			NameScope nameScope229 = _scope228;
			NameScope nameScope230 = _scope229;
			NameScope nameScope231 = _scope230;
			NameScope nameScope232 = _scope231;
			NameScope nameScope233 = _scope232;
			NameScope nameScope234 = _scope233;
			NameScope nameScope235 = _scope234;
			NameScope nameScope236 = _scope235;
			NameScope nameScope237 = _scope236;
			NameScope nameScope238 = _scope237;
			NameScope nameScope239 = _scope238;
			NameScope nameScope240 = _scope239;
			NameScope nameScope241 = _scope240;
			NameScope nameScope242 = _scope241;
			NameScope nameScope243 = _scope242;
			NameScope nameScope244 = _scope243;
			NameScope nameScope245 = _scope244;
			NameScope nameScope246 = _scope245;
			NameScope nameScope247 = _scope246;
			NameScope nameScope248 = _scope247;
			NameScope nameScope249 = _scope248;
			NameScope nameScope250 = _scope249;
			NameScope nameScope251 = _scope250;
			NameScope nameScope252 = _scope251;
			NameScope nameScope253 = _scope252;
			NameScope nameScope254 = _scope253;
			NameScope nameScope255 = _scope254;
			NameScope nameScope256 = _scope255;
			NameScope nameScope257 = _scope256;
			NameScope nameScope258 = _scope257;
			NameScope nameScope259 = _scope258;
			NameScope nameScope260 = _scope259;
			NameScope nameScope261 = _scope260;
			NameScope nameScope262 = _scope261;
			NameScope nameScope263 = _scope262;
			NameScope nameScope264 = _scope263;
			NameScope nameScope265 = _scope264;
			NameScope nameScope266 = _scope265;
			NameScope nameScope267 = _scope266;
			NameScope nameScope268 = _scope267;
			NameScope nameScope269 = _scope268;
			NameScope nameScope270 = _scope269;
			NameScope nameScope271 = _scope270;
			NameScope nameScope272 = _scope271;
			NameScope nameScope273 = _scope272;
			NameScope nameScope274 = _scope273;
			NameScope nameScope275 = _scope274;
			NameScope nameScope276 = _scope275;
			NameScope nameScope277 = _scope276;
			NameScope nameScope278 = _scope277;
			NameScope nameScope279 = _scope278;
			NameScope nameScope280 = _scope279;
			NameScope nameScope281 = _scope280;
			NameScope nameScope282 = _scope281;
			NameScope nameScope283 = _scope282;
			NameScope nameScope284 = _scope283;
			NameScope nameScope285 = _scope284;
			NameScope nameScope286 = _scope285;
			NameScope nameScope287 = _scope286;
			NameScope nameScope288 = _scope287;
			NameScope nameScope289 = _scope288;
			NameScope nameScope290 = _scope289;
			NameScope nameScope291 = _scope290;
			NameScope nameScope292 = _scope291;
			NameScope nameScope293 = _scope292;
			NameScope nameScope294 = _scope293;
			NameScope nameScope295 = _scope294;
			NameScope nameScope296 = _scope295;
			NameScope nameScope297 = _scope296;
			NameScope nameScope298 = _scope297;
			NameScope nameScope299 = _scope298;
			NameScope nameScope300 = _scope299;
			NameScope nameScope301 = _scope300;
			NameScope nameScope302 = _scope301;
			NameScope nameScope303 = _scope302;
			NameScope nameScope304 = _scope303;
			NameScope nameScope305 = _scope304;
			NameScope nameScope306 = _scope305;
			NameScope nameScope307 = _scope306;
			NameScope nameScope308 = _scope307;
			NameScope nameScope309 = _scope308;
			NameScope nameScope310 = _scope309;
			NameScope nameScope311 = _scope310;
			NameScope nameScope312 = _scope311;
			NameScope nameScope313 = _scope312;
			NameScope nameScope314 = _scope313;
			NameScope nameScope315 = _scope314;
			NameScope nameScope316 = _scope315;
			NameScope nameScope317 = _scope316;
			NameScope nameScope318 = _scope317;
			NameScope nameScope319 = _scope318;
			NameScope nameScope320 = _scope319;
			NameScope nameScope321 = _scope320;
			NameScope nameScope322 = _scope321;
			NameScope nameScope323 = _scope322;
			NameScope nameScope324 = _scope323;
			NameScope nameScope325 = _scope324;
			NameScope nameScope326 = _scope325;
			NameScope nameScope327 = _scope326;
			NameScope nameScope328 = _scope327;
			NameScope nameScope329 = _scope328;
			NameScope nameScope330 = _scope329;
			NameScope nameScope331 = _scope330;
			NameScope nameScope332 = _scope331;
			NameScope nameScope333 = _scope332;
			NameScope nameScope334 = _scope333;
			NameScope nameScope335 = _scope334;
			NameScope nameScope336 = _scope335;
			NameScope nameScope337 = _scope336;
			NameScope nameScope338 = _scope337;
			NameScope nameScope339 = _scope338;
			NameScope nameScope340 = _scope339;
			NameScope nameScope341 = _scope340;
			NameScope nameScope342 = _scope341;
			NameScope nameScope343 = _scope342;
			NameScope nameScope344 = _scope343;
			NameScope nameScope345 = _scope344;
			NameScope nameScope346 = _scope345;
			NameScope nameScope347 = _scope346;
			NameScope nameScope348 = _scope347;
			NameScope nameScope349 = _scope348;
			NameScope nameScope350 = _scope349;
			NameScope nameScope351 = _scope350;
			NameScope nameScope352 = _scope351;
			NameScope nameScope353 = _scope352;
			NameScope nameScope354 = _scope353;
			NameScope nameScope355 = _scope354;
			NameScope nameScope356 = _scope355;
			NameScope nameScope357 = _scope356;
			NameScope nameScope358 = _scope357;
			NameScope nameScope359 = _scope358;
			NameScope nameScope360 = _scope359;
			NameScope nameScope361 = _scope360;
			NameScope nameScope362 = _scope361;
			NameScope nameScope363 = _scope362;
			NameScope nameScope364 = _scope363;
			NameScope nameScope365 = _scope364;
			NameScope nameScope366 = _scope365;
			NameScope nameScope367 = _scope366;
			NameScope nameScope368 = _scope367;
			NameScope nameScope369 = _scope368;
			NameScope nameScope370 = _scope369;
			NameScope nameScope371 = _scope370;
			NameScope nameScope372 = _scope371;
			NameScope nameScope373 = _scope372;
			NameScope nameScope374 = _scope373;
			NameScope nameScope375 = _scope374;
			NameScope nameScope376 = _scope375;
			NameScope nameScope377 = _scope376;
			NameScope nameScope378 = _scope377;
			NameScope nameScope379 = _scope378;
			NameScope nameScope380 = _scope379;
			NameScope nameScope381 = _scope380;
			NameScope nameScope382 = _scope381;
			NameScope nameScope383 = _scope382;
			NameScope nameScope384 = _scope383;
			NameScope nameScope385 = _scope384;
			NameScope nameScope386 = _scope385;
			NameScope nameScope387 = _scope386;
			NameScope nameScope388 = _scope387;
			NameScope nameScope389 = _scope388;
			NameScope nameScope390 = _scope389;
			NameScope nameScope391 = _scope390;
			NameScope nameScope392 = _scope391;
			NameScope nameScope393 = _scope392;
			NameScope nameScope394 = _scope393;
			NameScope nameScope395 = _scope394;
			NameScope nameScope396 = _scope395;
			NameScope nameScope397 = _scope396;
			NameScope nameScope398 = _scope397;
			NameScope nameScope399 = _scope398;
			NameScope nameScope400 = _scope399;
			NameScope nameScope401 = _scope400;
			NameScope nameScope402 = _scope401;
			NameScope nameScope403 = _scope402;
			NameScope nameScope404 = _scope403;
			NameScope nameScope405 = _scope404;
			NameScope nameScope406 = _scope405;
			NameScope nameScope407 = _scope406;
			NameScope nameScope408 = _scope407;
			NameScope nameScope409 = _scope408;
			NameScope nameScope410 = _scope409;
			NameScope nameScope411 = _scope410;
			NameScope nameScope412 = _scope411;
			NameScope nameScope413 = _scope412;
			NameScope nameScope414 = _scope413;
			NameScope nameScope415 = _scope414;
			NameScope nameScope416 = _scope415;
			NameScope nameScope417 = _scope416;
			NameScope nameScope418 = _scope417;
			NameScope nameScope419 = _scope418;
			NameScope nameScope420 = _scope419;
			NameScope nameScope421 = _scope420;
			NameScope nameScope422 = _scope421;
			NameScope nameScope423 = _scope422;
			NameScope nameScope424 = _scope423;
			NameScope nameScope425 = _scope424;
			NameScope nameScope426 = _scope425;
			NameScope nameScope427 = _scope426;
			NameScope nameScope428 = _scope427;
			NameScope nameScope429 = _scope428;
			NameScope nameScope430 = _scope429;
			NameScope nameScope431 = _scope430;
			NameScope nameScope432 = _scope431;
			NameScope nameScope433 = _scope432;
			NameScope nameScope434 = _scope433;
			NameScope nameScope435 = _scope434;
			NameScope nameScope436 = _scope435;
			NameScope nameScope437 = _scope436;
			NameScope nameScope438 = _scope437;
			NameScope nameScope439 = _scope438;
			NameScope nameScope440 = _scope439;
			NameScope nameScope441 = _scope440;
			NameScope nameScope442 = _scope441;
			NameScope nameScope443 = _scope442;
			NameScope nameScope444 = _scope443;
			NameScope nameScope445 = _scope444;
			NameScope nameScope446 = _scope445;
			NameScope nameScope447 = _scope446;
			NameScope nameScope448 = _scope447;
			NameScope nameScope449 = _scope448;
			NameScope nameScope450 = _scope449;
			NameScope nameScope451 = _scope450;
			NameScope nameScope452 = _scope451;
			NameScope nameScope453 = _scope452;
			NameScope nameScope454 = _scope453;
			NameScope nameScope455 = _scope454;
			NameScope nameScope456 = _scope455;
			NameScope nameScope457 = _scope456;
			NameScope nameScope458 = _scope457;
			NameScope nameScope459 = _scope458;
			NameScope nameScope460 = _scope459;
			NameScope nameScope461 = _scope460;
			NameScope nameScope462 = _scope461;
			NameScope nameScope463 = _scope462;
			NameScope nameScope464 = _scope463;
			NameScope nameScope465 = _scope464;
			NameScope nameScope466 = _scope465;
			NameScope nameScope467 = _scope466;
			NameScope nameScope468 = _scope467;
			NameScope nameScope469 = _scope468;
			NameScope nameScope470 = _scope469;
			NameScope nameScope471 = _scope470;
			NameScope nameScope472 = _scope471;
			NameScope nameScope473 = _scope472;
			NameScope nameScope474 = _scope473;
			NameScope nameScope475 = _scope474;
			NameScope nameScope476 = _scope475;
			NameScope nameScope477 = _scope476;
			NameScope nameScope478 = _scope477;
			NameScope nameScope479 = _scope478;
			NameScope nameScope480 = _scope479;
			NameScope nameScope481 = _scope480;
			NameScope nameScope482 = _scope481;
			NameScope nameScope483 = _scope482;
			NameScope nameScope484 = _scope483;
			NameScope nameScope485 = _scope484;
			NameScope nameScope486 = _scope485;
			NameScope nameScope487 = _scope486;
			NameScope nameScope488 = _scope487;
			NameScope nameScope489 = _scope488;
			NameScope nameScope490 = _scope489;
			NameScope nameScope491 = _scope490;
			NameScope nameScope492 = _scope491;
			NameScope nameScope493 = _scope492;
			NameScope nameScope494 = _scope493;
			NameScope nameScope495 = _scope494;
			NameScope nameScope496 = _scope495;
			NameScope nameScope497 = _scope496;
			NameScope nameScope498 = _scope497;
			NameScope nameScope499 = _scope498;
			NameScope nameScope500 = _scope499;
			NameScope nameScope501 = _scope500;
			NameScope nameScope502 = _scope501;
			NameScope nameScope503 = _scope502;
			NameScope nameScope504 = _scope503;
			NameScope nameScope505 = _scope504;
			NameScope nameScope506 = _scope505;
			NameScope nameScope507 = _scope506;
			NameScope nameScope508 = _scope507;
			NameScope nameScope509 = _scope508;
			NameScope nameScope510 = _scope509;
			NameScope nameScope511 = _scope510;
			NameScope nameScope512 = _scope511;
			NameScope nameScope513 = _scope512;
			NameScope nameScope514 = _scope513;
			NameScope nameScope515 = _scope514;
			NameScope nameScope516 = _scope515;
			NameScope nameScope517 = _scope516;
			NameScope nameScope518 = _scope517;
			NameScope nameScope519 = _scope518;
			NameScope nameScope520 = _scope519;
			NameScope nameScope521 = _scope520;
			NameScope nameScope522 = _scope521;
			NameScope nameScope523 = _scope522;
			NameScope nameScope524 = _scope523;
			NameScope nameScope525 = _scope524;
			NameScope nameScope526 = _scope525;
			NameScope nameScope527 = _scope526;
			NameScope nameScope528 = _scope527;
			NameScope nameScope529 = _scope528;
			NameScope nameScope530 = _scope529;
			NameScope nameScope531 = _scope530;
			NameScope nameScope532 = _scope531;
			NameScope nameScope533 = _scope532;
			NameScope nameScope534 = _scope533;
			NameScope nameScope535 = _scope534;
			NameScope nameScope536 = _scope535;
			NameScope nameScope537 = _scope536;
			NameScope nameScope538 = _scope537;
			NameScope nameScope539 = _scope538;
			NameScope nameScope540 = _scope539;
			NameScope nameScope541 = _scope540;
			NameScope nameScope542 = _scope541;
			NameScope nameScope543 = _scope542;
			NameScope nameScope544 = _scope543;
			NameScope nameScope545 = _scope544;
			NameScope nameScope546 = _scope545;
			NameScope nameScope547 = _scope546;
			NameScope nameScope548 = _scope547;
			NameScope nameScope549 = _scope548;
			NameScope nameScope550 = _scope549;
			NameScope nameScope551 = _scope550;
			NameScope nameScope552 = _scope551;
			NameScope nameScope553 = _scope552;
			NameScope nameScope554 = _scope553;
			NameScope nameScope555 = _scope554;
			NameScope nameScope556 = _scope555;
			NameScope nameScope557 = _scope556;
			NameScope nameScope558 = _scope557;
			NameScope nameScope559 = _scope558;
			NameScope nameScope560 = _scope559;
			NameScope nameScope561 = _scope560;
			NameScope nameScope562 = _scope561;
			NameScope nameScope563 = _scope562;
			NameScope nameScope564 = _scope563;
			NameScope nameScope565 = _scope564;
			NameScope nameScope566 = _scope565;
			NameScope nameScope567 = _scope566;
			NameScope nameScope568 = _scope567;
			NameScope nameScope569 = _scope568;
			NameScope nameScope570 = _scope569;
			NameScope nameScope571 = _scope570;
			NameScope nameScope572 = _scope571;
			NameScope nameScope573 = _scope572;
			NameScope nameScope574 = _scope573;
			NameScope nameScope575 = _scope574;
			NameScope nameScope576 = _scope575;
			NameScope nameScope577 = _scope576;
			NameScope nameScope578 = _scope577;
			NameScope nameScope579 = _scope578;
			NameScope nameScope580 = _scope579;
			NameScope nameScope581 = _scope580;
			NameScope nameScope582 = _scope581;
			NameScope nameScope583 = _scope582;
			NameScope nameScope584 = _scope583;
			NameScope nameScope585 = _scope584;
			NameScope nameScope586 = _scope585;
			NameScope nameScope587 = _scope586;
			NameScope nameScope588 = _scope587;
			NameScope nameScope589 = _scope588;
			BindingExtension bindingExtension = new BindingExtension();
			TapGestureRecognizer tapGestureRecognizer = new TapGestureRecognizer();
			BindingExtension bindingExtension2 = new BindingExtension();
			Microsoft.Maui.Controls.Image image = new Microsoft.Maui.Controls.Image();
			BindingExtension bindingExtension3 = new BindingExtension();
			Label label = new Label();
			BindingExtension bindingExtension4 = new BindingExtension();
			BindingExtension bindingExtension5 = new BindingExtension();
			Label label2 = new Label();
			VerticalStackLayout verticalStackLayout = new VerticalStackLayout();
			StaticResourceExtension staticResourceExtension = new StaticResourceExtension();
			StaticResourceExtension staticResourceExtension2 = new StaticResourceExtension();
			BindingExtension bindingExtension6 = new BindingExtension();
			TapGestureRecognizer tapGestureRecognizer2 = new TapGestureRecognizer();
			StaticResourceExtension staticResourceExtension3 = new StaticResourceExtension();
			Label label3 = new Label();
			Border border = new Border();
			Grid grid = new Grid();
			NameScope nameScope590 = new NameScope();
			NameScope.SetNameScope(grid, nameScope590);
			tapGestureRecognizer.transientNamescope = nameScope590;
			image.transientNamescope = nameScope590;
			verticalStackLayout.transientNamescope = nameScope590;
			label.transientNamescope = nameScope590;
			label2.transientNamescope = nameScope590;
			border.transientNamescope = nameScope590;
			tapGestureRecognizer2.transientNamescope = nameScope590;
			label3.transientNamescope = nameScope590;
			grid.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(0.0, 4.0));
			grid.SetValue(VisualElement.MinimumHeightRequestProperty, 56.0);
			grid.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
			grid.SetValue(Grid.ColumnSpacingProperty, 12.0);
			tapGestureRecognizer.Tapped += root.SelectItem_Tapped;
			bindingExtension.Path = ".";
			BindingBase binding = ((IMarkupExtension<BindingBase>)bindingExtension).ProvideValue((IServiceProvider)null);
			tapGestureRecognizer.SetBinding(TapGestureRecognizer.CommandParameterProperty, binding);
			grid.GestureRecognizers.Add(tapGestureRecognizer);
			image.SetValue(Grid.ColumnProperty, 0);
			bindingExtension2.Path = "Thumb";
			BindingBase binding2 = ((IMarkupExtension<BindingBase>)bindingExtension2).ProvideValue((IServiceProvider)null);
			image.SetBinding(Microsoft.Maui.Controls.Image.SourceProperty, binding2);
			image.SetValue(VisualElement.WidthRequestProperty, 60.0);
			image.SetValue(VisualElement.HeightRequestProperty, 42.0);
			image.SetValue(Microsoft.Maui.Controls.Image.AspectProperty, Aspect.AspectFill);
			Border v2Thumb = new Border();
			v2Thumb.SetValue(VisualElement.WidthRequestProperty, 60.0);
			v2Thumb.SetValue(VisualElement.HeightRequestProperty, 42.0);
			DesignV2.BindBg(v2Thumb, "Surface2");
			v2Thumb.SetValue(Border.StrokeThicknessProperty, 0.0);
			v2Thumb.SetValue(Border.PaddingProperty, new Thickness(0.0));
			v2Thumb.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(8.0, 8.0, 8.0, 8.0)
			});
			v2Thumb.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			v2Thumb.SetValue(Border.ContentProperty, image);
			Grid.SetColumn(v2Thumb, 0);
			grid.Children.Add(v2Thumb);
			verticalStackLayout.SetValue(Grid.ColumnProperty, 1);
			verticalStackLayout.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			verticalStackLayout.SetValue(StackBase.SpacingProperty, 2.0);
			bindingExtension3.Path = "NameDisplay";
			BindingBase binding3 = ((IMarkupExtension<BindingBase>)bindingExtension3).ProvideValue((IServiceProvider)null);
			label.SetBinding(Label.TextProperty, binding3);
			label.SetValue(Label.FontSizeProperty, 14.0);
			label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
			label.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
			label.SetValue(Label.MaxLinesProperty, 1);
			verticalStackLayout.Children.Add(label);
			bindingExtension4.Path = "Status";
			BindingBase binding4 = ((IMarkupExtension<BindingBase>)bindingExtension4).ProvideValue((IServiceProvider)null);
			label2.SetBinding(Label.TextProperty, binding4);
			label2.SetValue(Label.FontSizeProperty, 12.0);
			bindingExtension5.Path = "StatusColor";
			BindingBase binding5 = ((IMarkupExtension<BindingBase>)bindingExtension5).ProvideValue((IServiceProvider)null);
			label2.SetBinding(Label.TextColorProperty, binding5);
			label2.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
			label2.SetValue(Label.MaxLinesProperty, 1);
			verticalStackLayout.Children.Add(label2);
			grid.Children.Add(verticalStackLayout);
			border.SetValue(Grid.ColumnProperty, 2);
			border.SetValue(VisualElement.WidthRequestProperty, 48.0);
			border.SetValue(VisualElement.HeightRequestProperty, 48.0);
			staticResourceExtension.Key = "CardBorder";
			XamlServiceProvider xamlServiceProvider = new XamlServiceProvider();
			Type? typeFromHandle = typeof(IProvideValueTarget);
			int length;
			object[] array = new object[(length = parentValues.Length) + 2];
			Array.Copy(parentValues, 0, array, 2, length);
			array[0] = border;
			array[1] = grid;
			object service;
			xamlServiceProvider.Add(typeFromHandle, service = new SimpleValueTargetProvider(array, Border.StrokeProperty, new NameScope[9] { nameScope590, nameScope590, nameScope590, nameScope73, nameScope69, nameScope58, nameScope48, nameScope18, nameScope }, notused: false));
			xamlServiceProvider.Add(typeof(IReferenceProvider), service);
			Type? typeFromHandle2 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver = new XmlNamespaceResolver();
			xmlNamespaceResolver.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider.Add(typeFromHandle2, new XamlTypeResolver(xmlNamespaceResolver, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_1).Assembly));
			xamlServiceProvider.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(63, 41)));
			object obj = ((IMarkupExtension)staticResourceExtension).ProvideValue((IServiceProvider)xamlServiceProvider);
			border.SetValue(Border.StrokeProperty, (obj == null || !typeof(BindingBase).IsAssignableFrom(obj.GetType())) ? obj : obj);
			border.SetValue(Border.StrokeThicknessProperty, 1.0);
			border.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
			});
			staticResourceExtension2.Key = "CardBg";
			XamlServiceProvider xamlServiceProvider2 = new XamlServiceProvider();
			Type? typeFromHandle3 = typeof(IProvideValueTarget);
			int length2;
			object[] array2 = new object[(length2 = parentValues.Length) + 2];
			Array.Copy(parentValues, 0, array2, 2, length2);
			array2[0] = border;
			array2[1] = grid;
			object service2;
			xamlServiceProvider2.Add(typeFromHandle3, service2 = new SimpleValueTargetProvider(array2, VisualElement.BackgroundColorProperty, new NameScope[9] { nameScope590, nameScope590, nameScope590, nameScope73, nameScope69, nameScope58, nameScope48, nameScope18, nameScope }, notused: false));
			xamlServiceProvider2.Add(typeof(IReferenceProvider), service2);
			Type? typeFromHandle4 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver2 = new XmlNamespaceResolver();
			xmlNamespaceResolver2.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver2.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver2.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider2.Add(typeFromHandle4, new XamlTypeResolver(xmlNamespaceResolver2, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_1).Assembly));
			xamlServiceProvider2.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(64, 73)));
			object obj2 = ((IMarkupExtension)staticResourceExtension2).ProvideValue((IServiceProvider)xamlServiceProvider2);
			border.SetValue(VisualElement.BackgroundColorProperty, (obj2 == null || !typeof(BindingBase).IsAssignableFrom(obj2.GetType())) ? obj2 : obj2);
			border.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border.BackgroundColor = Colors.Transparent;
			border.Background = Microsoft.Maui.Controls.Brush.Transparent;
			border.SetValue(Border.StrokeThicknessProperty, 0.0);
			border.SetValue(Border.PaddingProperty, new Thickness(0.0));
			border.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(22.0, 22.0, 22.0, 22.0)
			});
			tapGestureRecognizer2.Tapped += root.RemoveItem_Tapped;
			bindingExtension6.Path = ".";
			BindingBase binding6 = ((IMarkupExtension<BindingBase>)bindingExtension6).ProvideValue((IServiceProvider)null);
			tapGestureRecognizer2.SetBinding(TapGestureRecognizer.CommandParameterProperty, binding6);
			border.GestureRecognizers.Add(tapGestureRecognizer2);
			label3.SetValue(Label.TextProperty, "✕");
			staticResourceExtension3.Key = "Gray400";
			XamlServiceProvider xamlServiceProvider3 = new XamlServiceProvider();
			Type? typeFromHandle5 = typeof(IProvideValueTarget);
			int length3;
			object[] array3 = new object[(length3 = parentValues.Length) + 3];
			Array.Copy(parentValues, 0, array3, 3, length3);
			array3[0] = label3;
			array3[1] = border;
			array3[2] = grid;
			object service3;
			xamlServiceProvider3.Add(typeFromHandle5, service3 = new SimpleValueTargetProvider(array3, Label.TextColorProperty, new NameScope[10] { nameScope590, nameScope590, nameScope590, nameScope590, nameScope73, nameScope69, nameScope58, nameScope48, nameScope18, nameScope }, notused: false));
			xamlServiceProvider3.Add(typeof(IReferenceProvider), service3);
			Type? typeFromHandle6 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver3 = new XmlNamespaceResolver();
			xmlNamespaceResolver3.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver3.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver3.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider3.Add(typeFromHandle6, new XamlTypeResolver(xmlNamespaceResolver3, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_1).Assembly));
			xamlServiceProvider3.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(69, 53)));
			object obj3 = ((IMarkupExtension)staticResourceExtension3).ProvideValue((IServiceProvider)xamlServiceProvider3);
			label3.SetValue(Label.TextColorProperty, (obj3 == null || !typeof(BindingBase).IsAssignableFrom(obj3.GetType())) ? obj3 : obj3);
			label3.SetValue(Label.TextColorProperty, DesignV2.TextTertiary);
			label3.SetValue(Label.FontSizeProperty, 15.0);
			label3.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			label3.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			Microsoft.Maui.Controls.Image v2Trash = new Microsoft.Maui.Controls.Image();
			v2Trash.StyleId = "ALHDeleteIcon";
			v2Trash.SetValue(Microsoft.Maui.Controls.Image.SourceProperty, ImageSource.FromFile("icon_delete.png"));
			v2Trash.SetValue(VisualElement.WidthRequestProperty, 20.0);
			v2Trash.SetValue(VisualElement.HeightRequestProperty, 20.0);
			v2Trash.SetValue(Microsoft.Maui.Controls.Image.AspectProperty, Aspect.AspectFit);
			v2Trash.SetValue(View.InputTransparentProperty, true);
			v2Trash.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			v2Trash.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			label3.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
			border.SetValue(Border.ContentProperty, v2Trash);
			border.SetValue(SemanticProperties.DescriptionProperty, "移除这个视频");
			border.SetValue(SemanticProperties.HintProperty, "从列表移除，并删除这个视频的临时文件");
			grid.Children.Add(border);
			return grid;
		}
	}

	/// <summary>本页面固定负责的作业类型;由子类构造时确定,页面生命周期内不变,页内没有模式切换。</summary>
	protected readonly VideoJobKind JobKind;

	protected bool IsInterpPage => JobKind == VideoJobKind.Interpolate;

	protected string JobKindName => IsInterpPage ? "视频补帧" : "视频超分";

	private bool _historyShown;

	private bool _cfgSyncing;

	/// <summary>
	/// 档位/引擎下拉当前挂的是哪套列表(-1 未建,0 = RIFE 高质量两档,1 = ALH 三档,2 = RIFE 均衡三档)。
	/// 只有真正换引擎或模型才重建 ItemsSource:MAUI 的 Picker 改 ItemsSource 会把 SelectedIndex 冲成 -1
	/// 并回调 SelectedIndexChanged,列表没变还去重建只会多出一次闪烁和一次误写设置的机会。
	/// </summary>
	private int _cfgListMode = -1;

	/// <summary>
	/// 「开始」的防连点闸门。从点击到 <see cref="_batchRunning"/> 置位之间还隔着 Pro 确认框、
	/// 通知权限请求等多处 await,没有这道闸门时双击会连着弹两个确认框、把同一批视频入队两遍。
	/// </summary>
	private bool _starting;

	/// <summary>「选择视频」的防连点闸门:系统选片器是异步的,连点会开出两个选片器。</summary>
	private bool _picking;

	/// <summary>引擎行/档位行的 SelectRow 代理(原生 Picker 已隐藏,只为兼容既有事件链与回归断言保留)。</summary>
	private SelectRow VInterpEngineRow;

	private SelectRow VInterpCfgRow;

	/// <summary>「运行日志 ›」折叠条的箭头;日志默认收起,点一下展开。</summary>
	private Label _logToggleArrow;

	private Border _pickCard;

	private Label _pickHint;

	private bool _pageEntered;

	private readonly ObservableCollection<VideoItem> _items = new ObservableCollection<VideoItem>();

	/// <summary>本页本次批量入队的作业 → 列表项;页面只认这些作业,不碰别的页面的任务。</summary>
	private readonly Dictionary<string, VideoItem> _jobItems = new Dictionary<string, VideoItem>();

	/// <summary>本页仍在排队/运行的作业 Id,停止时只取消这些。</summary>
	private readonly HashSet<string> _activeJobIds = new HashSet<string>();

	private volatile bool _batchRunning;

	private CancellationTokenSource? _batchSource;
	private Task<BatchResult>? _batchTask;

	/// <summary>导出/保存相册进行中：与批量任务互斥，避免保存到一半又清空结果开始下一批。</summary>
	private bool _exporting => _batchRunning && _batchTask != null && _activeJobIds.Count == 0;

	/// <summary>用户已确认停止：停止请求发出到队列收尾之间保持“停止中…”不被每秒刷新的 ETA 覆盖。</summary>
	private bool _cancelRequested;

	/// <summary>队列进度事件单槽合并：后台线程只置脏标记，主线程最多排一个刷新回调。</summary>
	private int _queueRefreshScheduled;

	private int _queueRefreshDirty;

	private int _jobUiPending;

	/// <summary>同时最多两路做视频元数据探测，连续选很多片子时不把 CPU / 存储打满。</summary>
	private readonly SemaphoreSlim _metaProbeGate = new SemaphoreSlim(2, 2);

	private Border _logToggle;

	private IDispatcherTimer? _timer;

	private string _lastMsg = "";

	private Stopwatch _sw = new Stopwatch();

	private readonly ProgressEta _eta = new ProgressEta();

	private int _itemNo;

	private int _itemTotal;

	private static readonly string[] AnimeNames = DedupAlgorithms.AnimeLabels;

	private static readonly double[] AnimeDiv = DedupAlgorithms.AnimeDivisors;

	private Grid? DedupPhaseAlignAnimeRow;

	private Switch? DedupPhaseAlignAnimeCheck;

	private Grid? DedupPhaseAlignManualRow;

	private Switch? DedupPhaseAlignManualCheck;

	private Grid? DedupProtectSmallMotionRow;

	private Switch? DedupProtectSmallMotionCheck;

	private VerticalStackLayout? DedupMpRows;

	private SlideRow? DedupHiSlider;

	private SlideRow? DedupLoSlider;

	private SlideRow? DedupFracSlider;

	private VerticalStackLayout? DedupSceneRows;

	private SlideRow? DedupSceneSlider;

	private Label? DedupRiskHint;

	private bool _syncingPhaseAlign;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button PickVideoBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border VideoListCard;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private VerticalStackLayout VideoPlaceholder;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private CollectionView VideoList;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ActivityIndicator Busy;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ScrollView ParamScroll;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border VideoInfoCard;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label VideoInfoText;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border UpscaleCard;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup VScalePills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup VModelPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup IVScalePills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Picker VInterpEnginePick;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label VInterpCfgLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Picker VInterpCfgPick;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid VInterpModelRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup VInterpModelPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid VSceneCutRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Switch VSceneCutCheck;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow VSceneCutSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border DedupCard;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup DedupPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label DedupNeedInterp;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid DedupModeRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup DedupModePills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid DedupSmartRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup DedupSmartPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid DedupAnimeRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup DedupAnimePills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label DedupModeHint;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid DedupAlgoRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup DedupAlgoPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private VerticalStackLayout DedupSampleRows;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid DedupFpsRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup DedupFpsPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid DedupFpsInputRow;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Entry DedupFpsEntry;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private VerticalStackLayout DedupSsimRows;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow DedupSadSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow DedupSsimSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup VfrPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup VFmtPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Switch VAiMemPipeCheck;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border LogBox;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ScrollView LogScroll;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label LogLabel;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button RunBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label LockHint;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private VerticalStackLayout StatusBox;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ProgressBar ProgBar;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label Status;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid RunCtlBar;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button PauseBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button CancelBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid StopOverlay;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Grid ResultOverlay;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label ResultTitle;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Label ResultMsg;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button ResultOkBtn;

	protected override void OnAppearing()
	{
		base.OnAppearing();
		ResultOverlay.IsVisible = false;
		StopOverlay.IsVisible = false;
		JobHost.Changed -= OnJobChanged;
		JobHost.Changed += OnJobChanged;
		// 重复进入页面时重新接上作业队列,并按队列里的真实状态恢复列表/进度(任务重开)。
		VideoJobQueue.Changed -= OnQueueChanged;
		VideoJobQueue.Changed += OnQueueChanged;
		// 日志面板开关在设置页:「开着」的时候才需要复核一次,关掉时 RunBtn_Clicked 不会再点亮它。
		if (LogBox.IsVisible)
		{
			SetLogVisible(AppSettings.ShowLogPanel);
		}
		if (IsInterpPage)
		{
			SyncInterpPickers();
		}
		if (_batchRunning)
		{
			ApplyQueueSnapshot();
		}
		ApplyListCardHeight();
		RestoreRunControls(force: true);
		if (!_historyShown)
		{
			ShowHistoryHint();
		}
		DesignV2.RefreshCardShadows(this, DesignV2.IsDarkTheme);
		if (!_pageEntered)
		{
			_pageEntered = true;
			DesignV2.AnimatePageEnter(ParamScroll as VisualElement ?? this.Content as VisualElement);
		}
		else if (ParamScroll != null)
		{
			SpringMotion.AnimateTabEnter(ParamScroll, SpringMotion.LastTabDirection);
		}
	}

	/// <summary>
	/// 回到补帧页时把引擎/档位下拉与设置对齐(只读设置,不写回档位):
	/// 保存的是 ALH 但本机其实没有 libalhift.so 时静默退回 RIFE——主动选择才弹窗,回页不复读弹窗。
	/// </summary>
	private void SyncInterpPickers()
	{
		try
		{
			if (AppSettings.InterpEngine == 1 && !NativeProbe.HasAlh)
			{
				AppSettings.InterpEngine = 0;
				AppDebug.Log("⚠ 回到补帧页复核:本机缺少 ALH 光流原生库(libalhift.so),补帧引擎已回退 RIFE");
			}
			_cfgSyncing = true;
			try
			{
				VInterpEnginePick.SelectedIndex = ((AppSettings.InterpEngine == 1) ? 1 : 0);
			}
			finally
			{
				_cfgSyncing = false;
			}
			UpdateInterpCfgUi();
		}
		catch
		{
		}
	}

	protected override void OnDisappearing()
	{
		JobHost.Changed -= OnJobChanged;
		if (!_batchRunning) VideoJobQueue.Changed -= OnQueueChanged;
		try
		{
			if (DedupFpsEntry != null && DedupFpsEntry.IsFocused)
			{
				DedupFpsEntry.Unfocus();
			}
		}
		catch
		{
		}
		base.OnDisappearing();
	}

	// 标准和快速决定整帧尺寸，半分辨率光流有独立的尺寸策略，三者互斥。
	private static int CurrentConfigList => AppSettings.InterpEngine == 1 ? 1 : AppSettings.InterpModel == 0 ? 2 : 0;

	private void UpdateInterpCfgUi()
	{
		int mode = CurrentConfigList;
		bool alh = mode == 1;
		VInterpCfgLabel.Text = alh ? "ALH 档位" : "质量档";
		_cfgSyncing = true;
		try
		{
			if (_cfgListMode != mode)
			{
				VInterpCfgPick.ItemsSource = mode switch
				{
					1 => new[] { AlhFlowService.TierName(0), AlhFlowService.TierName(1), AlhFlowService.TierName(2) },
					2 => new[] { "标准", "快速（整帧缩小）", "半分辨率光流" },
					_ => new[] { "标准", "快速（整帧缩小）" }
				};
				_cfgListMode = mode;
			}
			VInterpCfgPick.SelectedIndex = alh ? Math.Clamp(AppSettings.AlhTier, 0, 2) : AppSettings.RifeQualityIndex;
			if (!alh) VInterpModelPills.Select(AppSettings.InterpModel == 1 ? 1 : 0);
		}
		finally
		{
			_cfgSyncing = false;
		}
		VInterpModelRow.IsVisible = !alh;
		SyncSelectRows();
	}

	private void ShowHistoryHint()
	{
		try
		{
			_historyShown = true;
			string text = AppDebug.Recent(30);
			if (text.Length > 0)
			{
				LogLabel.Text = "— 以下为上次运行留下的日志(末尾部分) —\n" + text;
			}
		}
		catch
		{
		}
	}

	/// <summary>
	/// Design V2 统一布局精修：卡片/分组/行对齐、圆角与边距规范、底部安全余量。
	/// 只改外观与布局层次,不碰任何业务标识符/事件/队列逻辑。
	/// </summary>
	private void ApplyDesignV2Polish()
	{
		try
		{
			DesignV2.BindBg(this, "AppBg");
			StylePrimary(RunBtn);
			StyleSecondary(PauseBtn);
			StyleDanger(CancelBtn);
			StylePickVideoButton();
			StyleCard(VideoListCard, CardRadius, CardPadding);
			// 列表卡高 = 上下 16dp 内边距 + 整数行 56dp；CollectionView 不再叠加额外 Margin。
			VideoList.Margin = new Thickness(0);
			Busy.SetDynamicResource(ActivityIndicator.ColorProperty, "Primary");

			// 小屏自适应：把左标右胶囊混合行统一成「上标 + 下全宽分段槽」，不再用固定 70dp 标签挤压控件。
			StackLabelOverPills(VInterpModelRow, VInterpModelPills);
			StackLabelOverPills(DedupModeRow, DedupModePills);
			StackLabelOverPills(DedupSmartRow, DedupSmartPills);
			StackLabelOverPills(DedupAnimeRow, DedupAnimePills);
			StackLabelOverPills(DedupAlgoRow, DedupAlgoPills);
			StackLabelOverPills(VfrPills?.Parent as Grid, VfrPills);
			StackLabelOverPills(VFmtPills?.Parent as Grid, VFmtPills);
			StackLabelOverControl(DedupFpsInputRow, DedupFpsEntry);
			if (DedupFpsEntry != null)
			{
				DedupFpsEntry.HeightRequest = MinRowHeight;
				DedupFpsEntry.SetDynamicResource(Entry.TextColorProperty, "TextPrimary");
				DedupFpsEntry.SetDynamicResource(Entry.PlaceholderColorProperty, "TextTertiary");
				DedupFpsEntry.SetDynamicResource(VisualElement.BackgroundColorProperty, "Surface2");
			}
			StyleToggleRow(VSceneCutRow, VSceneCutCheck);
			StyleToggleRow(VAiMemPipeCheck?.Parent as Grid, VAiMemPipeCheck);
			AttachLabelToggle(VSceneCutRow, VSceneCutCheck);
			if (VAiMemPipeCheck?.Parent is Grid aiRow)
			{
				AttachLabelToggle(aiRow, VAiMemPipeCheck);
			}
			StyleHintLabel(DedupNeedInterp);
			StyleHintLabel(DedupModeHint);
			StyleHintLabel(DedupRiskHint);
			if (DedupSampleRows != null) DedupSampleRows.Spacing = 8.0;
			if (DedupSsimRows != null) DedupSsimRows.Spacing = 8.0;
			if (DedupMpRows != null) DedupMpRows.Spacing = 8.0;
			if (DedupSceneRows != null) DedupSceneRows.Spacing = 8.0;
			foreach (SlideRow? slider in new SlideRow?[] { VSceneCutSlider, DedupSadSlider, DedupSsimSlider, DedupHiSlider, DedupLoSlider, DedupFracSlider, DedupSceneSlider })
			{
				if (slider != null)
				{
					slider.MinimumHeightRequest = MinRowHeight;
				}
			}

			if (ParamScroll?.Content is VerticalStackLayout paramStack)
			{
				paramStack.Spacing = CardGap;
				paramStack.Padding = new Thickness(PagePadding, 4.0, PagePadding, DesignV2.FloatingBarBottomPadding);
				List<Border> cards = paramStack.Children.OfType<Border>()
					.Where(card => !ReferenceEquals(card, LogBox)).ToList();
				foreach (Border card in cards)
				{
					StyleCard(card, CardRadius, CardPadding);
					PromoteCardTitleOutside(paramStack, card);
				}
				foreach (Border card in cards)
				{
					if (card.Content is VerticalStackLayout contentStack)
					{
						contentStack.Spacing = CardGap;
					}
				}
				if (UpscaleCard?.Content is VerticalStackLayout upscaleStack)
				{
					foreach (Label label in upscaleStack.Children.OfType<Label>())
					{
						StyleFieldLabel(label);
					}
				}
				if (IVScalePills?.Parent is VerticalStackLayout interpStack)
				{
					foreach (Label label in interpStack.Children.OfType<Label>())
					{
						StyleFieldLabel(label);
					}
				}
				// 去掉旧的透明占位 BoxView，页面间距统一由 12dp 流间距控制。
				List<BoxView> spacers = paramStack.Children.OfType<BoxView>().ToList();
				foreach (BoxView spacer in spacers)
				{
					paramStack.Children.Remove(spacer);
				}
			}
			StyleLogBox();
			StyleOverlay(StopOverlay);
			StyleOverlay(ResultOverlay);
			VideoList.ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem;
			ProgBar.HeightRequest = 6.0;
			ProgBar.BackgroundColor = Colors.Transparent;
			ProgBar.SetDynamicResource(ProgressBar.ProgressColorProperty, "Primary");
			StyleHintLabel(Status, "TextSecondary");
			Status.MaxLines = 4;
			Status.LineHeight = 1.4;
			StyleHintLabel(LockHint, "TextTertiary");
			LockHint.MaxLines = 2;
			LockHint.HorizontalTextAlignment = TextAlignment.Center;
			VideoInfoText.MaxLines = 6;
			VideoInfoText.FontSize = 13.0;
			VideoInfoText.LineHeight = 1.4;
			DesignV2.BindText(VideoInfoText, "TextSecondary");
			SetupSelectRows();
			SetupLogToggle();

			// 顶栏由 BrandHeader 统一处理 + 统一全屏滚动流（统一避让底部导航）
			if (Content is Grid pageRoot && ParamScroll?.Content is VerticalStackLayout scrollStack)
			{
				DesignV2.BindBg(pageRoot, "AppBg");
				pageRoot.Padding = new Thickness(0.0);
				pageRoot.RowSpacing = 0.0;
				pageRoot.RowDefinitions = new RowDefinitionCollection(
					new RowDefinition(GridLength.Auto),
					new RowDefinition(GridLength.Star));

				if (PickVideoBtn?.Parent is VerticalStackLayout headerStack)
				{
					headerStack.Spacing = 0.0;
					headerStack.Padding = new Thickness(PagePadding, 12.0, PagePadding, 0.0);
					Grid.SetRow(headerStack, 0);
				}

				// 将选视频卡与列表卡移入统一滚动流最顶部
				if (_pickCard != null)
				{
					if (_pickCard.Parent is Layout oldPickParent) oldPickParent.Children.Remove(_pickCard);
					scrollStack.Children.Insert(0, _pickCard);
				}
				if (VideoListCard != null)
				{
					pageRoot.Children.Remove(VideoListCard);
					int insertAt = _pickCard != null ? 1 : 0;
					scrollStack.Children.Insert(insertAt, VideoListCard);
				}

				// 将底部操作按钮、进度状态、暂停停止条并入滚动流末尾（位于折叠日志上方）
				View? runContainer = RunBtn?.Parent as View;
				View? statusContainer = StatusBox;
				View? ctlContainer = RunCtlBar;
				int logInsertIdx = _logToggle != null ? scrollStack.Children.IndexOf(_logToggle) : scrollStack.Children.Count;
				if (logInsertIdx < 0) logInsertIdx = scrollStack.Children.Count;

				if (runContainer != null && pageRoot.Children.Contains(runContainer))
				{
					pageRoot.Children.Remove(runContainer);
					scrollStack.Children.Insert(logInsertIdx++, runContainer);
				}
				if (statusContainer != null && pageRoot.Children.Contains(statusContainer))
				{
					pageRoot.Children.Remove(statusContainer);
					scrollStack.Children.Insert(logInsertIdx++, statusContainer);
				}
				if (ctlContainer != null && pageRoot.Children.Contains(ctlContainer))
				{
					pageRoot.Children.Remove(ctlContainer);
					ctlContainer.Margin = new Thickness(0.0);
					scrollStack.Children.Insert(logInsertIdx++, ctlContainer);
				}

				if (PickVideoBtn?.Parent is VerticalStackLayout brand) BrandHeader.FloatOver(pageRoot, brand, ParamScroll, scrollStack);
				ParamScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Never;
				if (StopOverlay != null)
				{
					Grid.SetRow(StopOverlay, 0);
					Grid.SetRowSpan(StopOverlay, 2);
				}
				if (ResultOverlay != null)
				{
					Grid.SetRow(ResultOverlay, 0);
					Grid.SetRowSpan(ResultOverlay, 2);
				}
			}

			PolishTextTree(this);
			DesignV2.TrackPage(this, static page => { foreach (var item in page._items) item.RefreshTheme(); });
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ 视觉精修失败(不影响功能): " + ex.Message.Split('\n')[0]);
		}
	}

	/// <summary>卡片统一：Design V2 圆角 18 + 1dp 柔边 + 16dp 内边距 + 轻弥散微影。</summary>
	private static void StyleCard(Border card, double radius, double padding)
	{
		if (card == null)
		{
			return;
		}
		DesignV2.BindCardTheme(card, radius);
		card.Padding = new Thickness(padding, DesignV2.Space16);
	}

	/// <summary>卡外分组标题：复用 DesignV2 统一分组头，左侧与卡片边缘对齐。</summary>
	private static Label MakeSectionHeader(string text)
	{
		return DesignV2.CreateSectionHeader(text, 0.0);
	}

	/// <summary>卡内字段小标题：13sp 半粗体 TextSecondary，统一左对齐。</summary>
	private static void StyleFieldLabel(Label? label)
	{
		if (label == null)
		{
			return;
		}
		label.FontSize = 13.0;
		label.FontAttributes = FontAttributes.Bold;
		label.HorizontalOptions = LayoutOptions.Start;
		label.HorizontalTextAlignment = TextAlignment.Start;
		label.VerticalOptions = LayoutOptions.Center;
		label.Margin = new Thickness(0.0);
		DesignV2.BindText(label, "TextSecondary");
	}

	/// <summary>说明/状态文字：最小 12sp、自动换行、统一动态主题色。</summary>
	private static void StyleHintLabel(Label? label, string key = "TextTertiary")
	{
		if (label == null)
		{
			return;
		}
		label.FontSize = DesignV2.FontCaption;
		label.LineBreakMode = LineBreakMode.WordWrap;
		DesignV2.BindText(label, key);
	}

	/// <summary>把「左标 + 右控件」的 Grid 行改为「上标 + 下全宽控件」，适配窄屏并统一左右对齐。</summary>
	private static void StackLabelOverControl(Grid? rowGrid, View? control)
	{
		if (rowGrid == null || control == null)
		{
			return;
		}
		Label? rowLbl = rowGrid.Children.OfType<Label>().FirstOrDefault();
		if (rowLbl == null)
		{
			return;
		}
		rowGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
		rowGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto));
		rowGrid.RowSpacing = 6.0;
		rowGrid.ColumnSpacing = 0.0;
		rowGrid.Padding = new Thickness(0.0);
		rowGrid.MinimumHeightRequest = 0.0;
		rowLbl.ClearValue(VisualElement.WidthRequestProperty);
		StyleFieldLabel(rowLbl);
		Grid.SetRow(rowLbl, 0);
		Grid.SetColumn(rowLbl, 0);
		Grid.SetColumnSpan(rowLbl, 1);
		Grid.SetRow(control, 1);
		Grid.SetColumn(control, 0);
		Grid.SetColumnSpan(control, 1);
		control.HorizontalOptions = LayoutOptions.Fill;
	}

	private static void StackLabelOverPills(Grid? rowGrid, PillGroup? pills)
	{
		StackLabelOverControl(rowGrid, pills);
	}

	/// <summary>开关行：最小 48dp，左侧主文字、右侧原生 Switch，整行可点。</summary>
	private static void StyleToggleRow(Grid? row, Switch? toggle)
	{
		if (row == null)
		{
			return;
		}
		row.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto));
		row.ColumnSpacing = 8.0;
		row.Padding = new Thickness(0.0);
		row.MinimumHeightRequest = MinRowHeight;
		Label? lbl = row.Children.OfType<Label>().FirstOrDefault();
		if (lbl != null)
		{
			lbl.FontSize = DesignV2.FontBody;
			lbl.HorizontalOptions = LayoutOptions.Fill;
			lbl.VerticalOptions = LayoutOptions.Center;
			lbl.VerticalTextAlignment = TextAlignment.Center;
			lbl.MinimumHeightRequest = MinRowHeight;
			lbl.LineBreakMode = LineBreakMode.WordWrap;
			DesignV2.BindText(lbl, "TextPrimary");
			Grid.SetColumn(lbl, 0);
			Grid.SetColumnSpan(lbl, 1);
		}
		if (toggle != null)
		{
			toggle.HorizontalOptions = LayoutOptions.End;
			toggle.VerticalOptions = LayoutOptions.Center;
			toggle.MinimumHeightRequest = MinRowHeight;
			toggle.HeightRequest = MinRowHeight;
			if (lbl != null && !string.IsNullOrWhiteSpace(lbl.Text))
			{
				toggle.SetValue(SemanticProperties.DescriptionProperty, lbl.Text);
			}
			Grid.SetColumn(toggle, 1);
			Grid.SetColumnSpan(toggle, 1);
		}
	}

	/// <summary>开关行：点文字也能切换（只挂一次手势，避免与 Switch 自身点击重复触发）。</summary>
	private static void AttachLabelToggle(Grid? row, Switch? toggle)
	{
		if (row == null || toggle == null)
		{
			return;
		}
		foreach (Label label in row.Children.OfType<Label>())
		{
			if (label.GestureRecognizers.OfType<TapGestureRecognizer>().Any())
			{
				continue;
			}
			TapGestureRecognizer tap = new TapGestureRecognizer();
			tap.Tapped += delegate
			{
				if (toggle.IsEnabled && row.IsEnabled) toggle.IsToggled = !toggle.IsToggled;
			};
			label.GestureRecognizers.Add(tap);
		}
	}

	/// <summary>卡外分组小标题：将卡内首行大标题提拔到卡片上方外部（无冗余横线，与图片页/设置页统一）。</summary>
	private static void PromoteCardTitleOutside(VerticalStackLayout parentStack, Border card)
	{
		if (card?.Content is not VerticalStackLayout stack || stack.Children.Count == 0)
		{
			return;
		}
		if (stack.Children[0] is not Label titleLbl || string.IsNullOrWhiteSpace(titleLbl.Text))
		{
			return;
		}
		string raw = titleLbl.Text.Trim();
		string headerText = raw switch
		{
			"补帧(倍数)" => "补帧设置",
			"超分(输出倍率)" => "视频超分",
			"导出" => "导出设置",
			_ => raw
		};
		stack.Spacing = CardGap;
		// 卡片首行改作第一个选项的小标题（如「补帧倍率」「输出倍率」），或直接移出到卡外分组头
		if (raw == "补帧(倍数)")
		{
			titleLbl.Text = "补帧倍率";
			StyleFieldLabel(titleLbl);
		}
		else if (raw == "超分(输出倍率)")
		{
			titleLbl.Text = "输出倍率";
			StyleFieldLabel(titleLbl);
		}
		else
		{
			stack.Children.RemoveAt(0);
		}
		int idx = parentStack.Children.IndexOf(card);
		if (idx >= 0)
		{
			Label header = MakeSectionHeader(headerText);
			header.IsVisible = card.IsVisible;
			card.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(VisualElement.IsVisible))
				{
					header.IsVisible = card.IsVisible;
				}
			};
			parentStack.Children.Insert(idx, header);
		}
	}

	private static void StylePrimary(Button button)
	{
		if (button == null)
		{
			return;
		}
		DesignV2.ApplyPrimaryButton(button, DesignV2.HeightButton, DesignV2.FontButton);
	}

	private static void StyleSecondary(Button button)
	{
		if (button == null)
		{
			return;
		}
		DesignV2.ApplySecondaryButton(button, DesignV2.HeightButtonSm, DesignV2.FontButtonSm);
	}

	private static void StyleDanger(Button button)
	{
		if (button == null)
		{
			return;
		}
		DesignV2.ApplyDangerButton(button, DesignV2.HeightButtonSm, DesignV2.FontButtonSm);
	}

	/// <summary>选片卡片内的副标题说明（导入过程中会临时替换成进度提示）。</summary>
	private const string DefaultPickHint = "支持 MP4 / MKV / MOV";

	/// <summary>「选择视频」顶部输入卡：与图片放大页 UpscalePage 同规对齐（圆角徽章 + 居中图标 + 格式副标题）。</summary>
	private void StylePickVideoButton()
	{
		if (PickVideoBtn == null || _pickCard != null)
		{
			return;
		}
		PickVideoBtn.IsVisible = false;
		PickVideoBtn.HeightRequest = 0.0;
		Microsoft.Maui.Controls.Image uploadIcon = new Microsoft.Maui.Controls.Image
		{
			StyleId = "ALHAccentIcon",
			Source = ImageSource.FromFile("icon_upload.png"),
			WidthRequest = 22.0,
			HeightRequest = 22.0,
			Aspect = Aspect.AspectFit,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
			InputTransparent = true
		};
		Border uploadBadge = new Border
		{
			WidthRequest = 44.0,
			HeightRequest = 44.0,
			Padding = new Thickness(0.0),
			StrokeThickness = 0.0,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(14.0) },
			VerticalOptions = LayoutOptions.Center,
			HorizontalOptions = LayoutOptions.Start,
			InputTransparent = true,
			Content = uploadIcon
		};
		DesignV2.BindBg(uploadBadge, "IconBadgeBg");

		Label pickTitle = new Label
		{
			Text = "选择视频",
			FontSize = 15.0,
			FontAttributes = FontAttributes.Bold,
			LineBreakMode = LineBreakMode.WordWrap
		};
		DesignV2.BindText(pickTitle, "TextPrimary");

		Label pickHint = new Label
		{
			Text = DefaultPickHint,
			FontSize = DesignV2.FontCaption,
			LineBreakMode = LineBreakMode.WordWrap
		};
		DesignV2.BindText(pickHint, "TextTertiary");
		_pickHint = pickHint;

		VerticalStackLayout pickText = new VerticalStackLayout
		{
			Spacing = 3.0,
			VerticalOptions = LayoutOptions.Center
		};
		pickText.Children.Add(pickTitle);
		pickText.Children.Add(pickHint);

		Label pickArrow = new Label
		{
			Text = "›",
			FontSize = 20.0,
			VerticalOptions = LayoutOptions.Center,
			HorizontalOptions = LayoutOptions.End,
			InputTransparent = true
		};
		DesignV2.BindText(pickArrow, "TextQuaternary");

		Grid pickGrid = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 14.0,
			VerticalOptions = LayoutOptions.Center
		};
		pickGrid.Children.Add(uploadBadge);
		Grid.SetColumn(pickText, 1);
		pickGrid.Children.Add(pickText);
		Grid.SetColumn(pickArrow, 2);
		pickGrid.Children.Add(pickArrow);

		Border pickCard = new Border
		{
			StyleId = "ALHPickVideoCard",
			MinimumHeightRequest = 80.0,
			Padding = new Thickness(CardPadding, DesignV2.Space16),
			StrokeShape = new RoundRectangle
			{
				CornerRadius = new CornerRadius(CardRadius)
			},
			StrokeThickness = 1.0,
			Content = pickGrid,
			Opacity = (PickVideoBtn.IsEnabled ? 1.0 : 0.5)
		};
		DesignV2.BindCardTheme(pickCard, CardRadius);
		pickCard.SetValue(SemanticProperties.DescriptionProperty, "选择视频");
		pickCard.SetValue(SemanticProperties.HintProperty, "打开系统文件选择器选择一个或多个视频");
		TapGestureRecognizer pickTap = new TapGestureRecognizer();
		pickTap.Tapped += PickCard_Tapped;
		pickCard.GestureRecognizers.Add(pickTap);
		_pickCard = pickCard;
		PickVideoBtn.PropertyChanged += PickVideoBtn_PropertyChanged;
		if (PickVideoBtn.Parent is Layout parent)
		{
			int index = parent.Children.IndexOf(PickVideoBtn);
			if (index >= 0)
			{
				parent.Children.Insert(index + 1, pickCard);
			}
			else
			{
				parent.Children.Add(pickCard);
			}
		}
	}

	/// <summary>输入卡点击：弹簧按压反馈 + 复用原来的选片逻辑。</summary>
	private void PickCard_Tapped(object sender, TappedEventArgs e)
	{
		if (PickVideoBtn == null || !PickVideoBtn.IsEnabled)
		{
			return;
		}
		_ = AnimatePickCardAsync();
		PickVideoBtn_Clicked(PickVideoBtn, EventArgs.Empty);
	}

	private async Task AnimatePickCardAsync()
	{
		try
		{
			if (_pickCard == null || SpringMotion.IsReducedMotion())
			{
				return;
			}
			_pickCard.CancelAnimations();
			await _pickCard.ScaleTo(0.97, 75u, Easing.CubicOut);
			await _pickCard.ScaleTo(1.0, 220u, SpringMotion.SpringSnappy);
		}
		catch
		{
		}
	}

	/// <summary>处理中把输入卡一起置灰（PickVideoBtn.IsEnabled 仍由原业务代码驱动）。</summary>
	private void PickVideoBtn_PropertyChanged(object sender, PropertyChangedEventArgs e)
	{
		if (e == null || e.PropertyName != "IsEnabled")
		{
			return;
		}
		try
		{
			if (_pickCard != null)
			{
				_pickCard.Opacity = (PickVideoBtn.IsEnabled ? 1.0 : 0.5);
			}
		}
		catch
		{
		}
	}

	private void StyleLogBox()
	{
		if (LogBox == null)
		{
			return;
		}
		StyleCard(LogBox, CardRadius, CardPadding);
		if (LogScroll != null)
		{
			LogScroll.HeightRequest = 104.0;
		}
		StyleHintLabel(LogLabel);
	}

	/// <summary>弹层统一为双主题卡片质感：圆角 18、内边距 16、外边距 16。</summary>
	private void StyleOverlay(Grid overlay)
	{
		if (overlay == null)
		{
			return;
		}
		DesignV2.BindBg(overlay, "OverlayMask");
		Border panel = FindDescendantBorder(overlay);
		if (panel != null)
		{
			StyleCard(panel, CardRadius, CardPadding);
			panel.Margin = new Thickness(PagePadding);
		}
		foreach (Button button in FindDescendantButtons(overlay))
		{
			if (button.Text == "确定")
			{
				if (overlay == ResultOverlay)
				{
					StylePrimary(button);
				}
				else
				{
					StyleDanger(button);
				}
			}
			else
			{
				StyleSecondary(button);
			}
		}
	}

	private static Border FindDescendantBorder(IVisualTreeElement root)
	{
		foreach (IVisualTreeElement child in root.GetVisualChildren())
		{
			if (child is Border border)
			{
				return border;
			}
			Border nested = FindDescendantBorder(child);
			if (nested != null)
			{
				return nested;
			}
		}
		return null;
	}

	private static List<Button> FindDescendantButtons(IVisualTreeElement root)
	{
		List<Button> buttons = new List<Button>();
		CollectButtons(root, buttons);
		return buttons;
	}

	private static void CollectButtons(IVisualTreeElement node, List<Button> buttons)
	{
		foreach (IVisualTreeElement child in node.GetVisualChildren())
		{
			if (child is Button button)
			{
				buttons.Add(button);
			}
			CollectButtons(child, buttons);
		}
	}

	/// <summary>
	/// 原生 Picker 退到幕后：界面换成共用 SelectRow + 共用选择弹层，
	/// 同时保留 Picker 对象、ItemsSource 与 SelectedIndexChanged 全部事件链，
	/// 因此「-1 重置/旧列表回调/缺库拦截/Pro 确认」等原有守卫逻辑一行不改。
	/// </summary>
	private void SetupSelectRows()
	{
		if (!IsInterpPage || VInterpEnginePick == null || VInterpCfgPick == null)
		{
			return;
		}
		if (VInterpEnginePick.Parent is Grid engineRow && VInterpEngineRow == null)
		{
			VInterpEnginePick.IsVisible = false;
			foreach (Label label in engineRow.Children.OfType<Label>())
			{
				label.IsVisible = false;
			}
			SelectRow row = new SelectRow
			{
				Title = "补帧算法",
				HorizontalOptions = LayoutOptions.Fill,
				MinimumHeightRequest = MinRowHeight
			};
			Grid.SetColumn(row, 0);
			Grid.SetColumnSpan(row, 2);
			engineRow.Children.Add(row);
			VInterpEngineRow = row;
			row.Tapped += async delegate
			{
				await ShowPickerSheetAsync("选择补帧算法", VInterpEnginePick);
			};
		}
		if (VInterpCfgPick.Parent is Grid cfgRow && VInterpCfgRow == null)
		{
			VInterpCfgPick.IsVisible = false;
			foreach (Label label in cfgRow.Children.OfType<Label>())
			{
				label.IsVisible = false;
			}
			SelectRow row2 = new SelectRow
			{
				Title = VInterpCfgLabel?.Text ?? "质量档",
				HorizontalOptions = LayoutOptions.Fill,
				MinimumHeightRequest = MinRowHeight
			};
			Grid.SetColumn(row2, 0);
			Grid.SetColumnSpan(row2, 2);
			cfgRow.Children.Add(row2);
			VInterpCfgRow = row2;
			row2.Tapped += async delegate
			{
				await ShowPickerSheetAsync(VInterpCfgLabel?.Text ?? "质量档", VInterpCfgPick);
			};
		}
		SyncSelectRows();
	}

	/// <summary>共用选择弹层选完后写回隐藏的 Picker，由它原有的 handler 校验并持久化设置。</summary>
	private async Task ShowPickerSheetAsync(string title, Picker picker)
	{
		try
		{
			if (picker?.ItemsSource == null)
			{
				return;
			}
			string[] options = picker.ItemsSource.Cast<object>()
				.Select(o => o?.ToString() ?? "")
				.Where(s => s.Length > 0)
				.ToArray();
			if (options.Length == 0)
			{
				return;
			}
			string? current = picker.SelectedItem?.ToString();
			string? choice = await ModalLayer.ChooseAsync(this, title, options, current);
			if (string.IsNullOrEmpty(choice) || choice == "取消")
			{
				return;
			}
			int index = Array.IndexOf(options, choice);
			if (index >= 0 && index != picker.SelectedIndex)
			{
				picker.SelectedIndex = index;
			}
			SyncSelectRows();
		}
		catch (Exception ex)
		{
			AppDebug.Log("⚠ 选择面板打开失败: " + ex.Message.Split('\n')[0]);
		}
	}

	private void SyncSelectRows()
	{
		try
		{
			if (VInterpEngineRow != null)
			{
				VInterpEngineRow.ValueText = PickerText(VInterpEnginePick);
			}
			if (VInterpCfgRow != null)
			{
				VInterpCfgRow.Title = VInterpCfgLabel?.Text ?? "质量档";
				VInterpCfgRow.ValueText = PickerText(VInterpCfgPick);
			}
		}
		catch
		{
		}
	}

	private static string PickerText(Picker picker)
	{
		try
		{
			int index = picker?.SelectedIndex ?? -1;
			if (picker?.ItemsSource != null && index >= 0 && index < picker.ItemsSource.Count)
			{
				string text = picker.ItemsSource[index]?.ToString();
				if (!string.IsNullOrEmpty(text))
				{
					return text;
				}
			}
		}
		catch
		{
		}
		return "未选择";
	}

	/// <summary>运行日志默认折叠成一行「运行日志 ›」,点开才展开原日志面板(LogBox/LogScroll/LogLabel 对象不变)。</summary>
	private void SetupLogToggle()
	{
		if (LogBox?.Parent is not Layout parent || _logToggleArrow != null)
		{
			return;
		}
		Border toggle = new Border
		{
			Padding = new Thickness(16.0, 0.0),
			HeightRequest = 48.0,
			MinimumHeightRequest = 48.0,
			StrokeThickness = 0.0,
			BackgroundColor = Colors.Transparent
		};
		toggle.Shadow = null;
		Grid grid = new Grid
		{
			ColumnSpacing = 8.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
		Label title = new Label
		{
			Text = "运行日志",
			FontSize = 13.0,
			FontAttributes = FontAttributes.Bold,
			VerticalTextAlignment = TextAlignment.Center,
			VerticalOptions = LayoutOptions.Center
		};
		DesignV2.BindText(title, "TextSecondary");
		Label arrow = new Label
		{
			Text = "›",
			FontSize = 17.0,
			VerticalTextAlignment = TextAlignment.Center,
			VerticalOptions = LayoutOptions.Center,
			HorizontalTextAlignment = TextAlignment.End
		};
		DesignV2.BindText(arrow, "TextTertiary");
		grid.Children.Add(title);
		Grid.SetColumn(title, 0);
		grid.Children.Add(arrow);
		Grid.SetColumn(arrow, 1);
		toggle.Content = grid;
		toggle.SetValue(SemanticProperties.DescriptionProperty, "运行日志，已收起，点按展开");
		toggle.SetValue(SemanticProperties.HintProperty, "展开或收起实时运行日志");
		TapGestureRecognizer tap = new TapGestureRecognizer();
		tap.Tapped += delegate
		{
			SetLogVisible(!LogBox.IsVisible);
		};
		toggle.GestureRecognizers.Add(tap);
		int index = parent.Children.IndexOf(LogBox);
		if (index >= 0)
		{
			parent.Children.Insert(index, toggle);
		}
		else
		{
			parent.Children.Add(toggle);
		}
		_logToggle = toggle;
		_logToggleArrow = arrow;
		SetLogVisible(false);
	}

	private void SetLogVisible(bool visible)
	{
		if (LogBox == null)
		{
			return;
		}
		LogBox.IsVisible = visible;
		if (_logToggleArrow != null)
		{
			// 统一用「›」旋转，不再切换成向下箭头字符（U+2304）——部分安卓字体缺这个字形，展开后会变成方块。
			_logToggleArrow.Rotation = (visible ? 90 : 0);
		}
		try
		{
			if (_logToggle != null)
			{
				_logToggle.SetValue(SemanticProperties.DescriptionProperty, visible ? "运行日志，已展开，点按收起" : "运行日志，已收起，点按展开");
			}
		}
		catch
		{
		}
	}

	/// <summary>全局文字阶梯与双主题动态色绑定：12sp 以下说明文字统一抬到 12sp，旧静态色切为 DynamicResource。</summary>
	private static void PolishTextTree(IVisualTreeElement node)
	{
		if (node == null || node is PillGroup || node is SelectRow || node is SlideRow)
		{
			return;
		}
		if (node is Label label)
		{
			try
			{
				bool bumped = false;
				if (label.FontSize > 0.0 && label.FontSize < DesignV2.FontCaption)
				{
					label.FontSize = DesignV2.FontCaption;
					bumped = true;
				}
				if (label.GetValue(DesignV2.TextThemeKeyProperty) == null)
				{
					Microsoft.Maui.Graphics.Color color = label.TextColor;
					if (color != null)
					{
						if (NearRgb(color, 255, 255, 255) || NearRgb(color, 242, 243, 245) || NearRgb(color, 241, 245, 249) || NearRgb(color, 17, 24, 39))
						{
							DesignV2.BindText(label, "TextPrimary");
						}
						else if (NearRgb(color, 138, 144, 153) || NearRgb(color, 138, 147, 162) || NearRgb(color, 100, 116, 139) || NearRgb(color, 110, 110, 110) || NearRgb(color, 64, 64, 64)
							|| (bumped && IsNeutralGrey(color)))
						{
							DesignV2.BindText(label, "TextTertiary");
						}
						else if (NearRgb(color, 168, 173, 181) || NearRgb(color, 164, 174, 188) || NearRgb(color, 71, 85, 105) || NearRgb(color, 149, 155, 163)
							|| NearRgb(color, 148, 148, 148) || NearRgb(color, 172, 172, 172) || NearRgb(color, 200, 205, 212) || NearRgb(color, 225, 225, 225))
						{
							DesignV2.BindText(label, "TextSecondary");
						}
					}
				}
			}
			catch
			{
			}
		}
		try
		{
			foreach (IVisualTreeElement child in node.GetVisualChildren())
			{
				PolishTextTree(child);
			}
		}
		catch
		{
		}
	}

	private static bool NearRgb(Microsoft.Maui.Graphics.Color color, int r, int g, int b)
	{
		return color.Alpha > 0.99f
			&& Math.Abs(color.Red * 255f - (float)r) < 3f
			&& Math.Abs(color.Green * 255f - (float)g) < 3f
			&& Math.Abs(color.Blue * 255f - (float)b) < 3f;
	}

	/// <summary>中性灰(不含近黑/近白):只用于把被抬高档位的暗灰说明文字统一成 TextTertiary。</summary>
	private static bool IsNeutralGrey(Microsoft.Maui.Graphics.Color color)
	{
		if (color.Alpha < 0.99f)
		{
			return false;
		}
		float r = color.Red;
		float g = color.Green;
		float b = color.Blue;
		return Math.Abs(r - g) < 0.02f && Math.Abs(g - b) < 0.02f && r > 0.3f && r < 0.75f;
	}

	protected VideoJobPageBase(VideoJobKind kind)
	{
		JobKind = kind;
		InitializeComponent();
		InitializePage();
	}

	/// <summary>
	/// 公共交互 + 本页面自己的参数初始化。补帧页只建补帧/去重参数,超分页只建超分参数;
	/// 不属于本页的卡片在 <see cref="InitializeComponent"/> 阶段就不会挂进可视树,因此页内不存在模式切换。
	/// </summary>
	private void InitializePage()
	{
		VideoList.ItemsSource = _items;
		SizeChanged += delegate
		{
			ApplyListCardHeight();
		};
		if (DedupFpsEntry != null)
		{
			// 自定义帧率输入框在参数区靠下：键盘弹出后把它滚到视野中间，回车/完成即收键盘。
			DedupFpsEntry.Focused += DedupFpsEntry_Focused;
			DedupFpsEntry.Completed += DedupFpsEntry_Completed;
		}
		// 日志面板开关不再订阅 AppSettings.ShowLogChanged:
		// 那是静态事件,订阅了会把页面钉在事件源上(页面被 Shell 缓存,等于永不释放),
		// 而且开关在设置页、切换时本页根本不可见。改为在 OnAppearing 里按最新设置复核一次。
		VFmtPills.SetOptions(new string[2] { "MP4 标准", "MP4 高质量" });
		VfrPills.SetOptions(new string[2] { "关", "自动" });
		VfrPills.Select(1);
		VAiMemPipeCheck.IsToggled = AppSettings.AiMemoryPipe;
		VAiMemPipeCheck.Toggled += delegate
		{
			AppSettings.AiMemoryPipe = VAiMemPipeCheck.IsToggled;
		};
		if (IsInterpPage)
		{
			IVScalePills.SetOptions(new string[3] { "2x", "3x", "4x" });
			IVScalePills.Select(0);
			bool alhReady = NativeProbe.HasAlh;
			VInterpEnginePick.ItemsSource = new string[2] { "RIFE", (alhReady ? "ALH Frame" : "ALH Frame(本机不可用)") };
			if (!alhReady && AppSettings.InterpEngine == 1)
			{
				AppSettings.InterpEngine = 0;
				AppDebug.Log("⚠ 本机缺少 ALH 光流原生库(libalhift.so),补帧引擎已回退 RIFE");
			}
			VInterpEnginePick.SelectedIndex = ((AppSettings.InterpEngine == 1) ? 1 : 0);
			VInterpEnginePick.SelectedIndexChanged += delegate
			{
				if (_cfgSyncing || VInterpEnginePick.SelectedIndex < 0)
				{
					return;
				}
				if (VInterpEnginePick.SelectedIndex == 1 && !NativeProbe.HasAlh)
				{
					_cfgSyncing = true;
					try
					{
						VInterpEnginePick.SelectedIndex = 0;
					}
					finally
					{
						_cfgSyncing = false;
					}
					AppSettings.InterpEngine = 0;
					AppDebug.LogAction("视频补帧页:本机缺少 ALH 光流原生库,补帧算法保持 RIFE");
					UpdateInterpCfgUi();
					MainThread.BeginInvokeOnMainThread(async delegate
					{
						try
						{
							await DisplayAlert("ALH Frame 不可用", "本机缺少 ALH 光流原生库(libalhift.so),补帧已切回 RIFE。", "知道了");
						}
						catch
						{
						}
					});
					return;
				}
				AppSettings.InterpEngine = ((VInterpEnginePick.SelectedIndex == 1) ? 1 : 0);
				AppDebug.LogAction($"视频补帧页:补帧算法 → {VInterpEnginePick.SelectedItem}");
				UpdateInterpCfgUi();
			};
			VInterpCfgPick.SelectedIndexChanged += delegate
			{
				if (_cfgSyncing)
				{
					return;
				}
				int selectedIndex = VInterpCfgPick.SelectedIndex;
				if (selectedIndex < 0)
				{
					// 重建列表/被平台重置时的 -1 不是用户选择,直接丢掉,别把档位写成“第一项”。
					return;
				}
				// 列表与当前引擎对不上,说明正处在换引擎的瞬时状态(可能晚到一次回调),这种事件不写回设置。
				if (_cfgListMode != CurrentConfigList)
				{
					return;
				}
				if (AppSettings.InterpEngine == 1)
				{
					AppSettings.AlhTier = Math.Clamp(selectedIndex, 0, 2);
				}
				else
				{
					AppSettings.RifeQualityIndex = selectedIndex;
				}
				SyncSelectRows();
			};
			VInterpModelPills.SetOptions(new string[2] { "均衡", "高质量" });
			VInterpModelPills.Select((AppSettings.InterpModel == 1) ? 1 : 0);
			VInterpModelPills.SelectionChanged += delegate
			{
				if (_cfgSyncing) return;
				AppSettings.InterpModel = VInterpModelPills.SelectedIndex;
				UpdateInterpCfgUi();
			};
			UpdateInterpCfgUi();
			DedupPills.SetOptions(new string[2] { "关", "开" });
			DedupModePills.SetOptions(new string[3] { "智能检测", "动漫模式", "手动模式" });
			DedupSmartPills.SetOptions(new string[3] { "保守", "均衡", "激进" });
			DedupSmartPills.Select(1);
			DedupAnimePills.SetOptions(DedupAlgorithms.AnimeLabels);
			DedupAlgoPills.SetOptions(new string[4] { "内容帧率采样", "帧差+SSIM 精确去重", "重复帧检测", "画面变化阈值" });
			BuildAlignedDedupControls();
			DedupPills.SelectionChanged += UpdateDedupRows;
			DedupModePills.SelectionChanged += UpdateDedupRows;
			DedupAlgoPills.SelectionChanged += UpdateDedupRows;
			DedupAnimePills.SelectionChanged += UpdateDedupRows;
			DedupSmartPills.SelectionChanged += UpdateDedupRows;
			IVScalePills.SelectionChanged += ApplyInterpRows;
			IVScalePills.SelectionChanged += UpdateDedupRows;
			VSceneCutCheck.Toggled += delegate
			{
				ApplyInterpRows();
			};
			ApplyInterpRows();
			UpdateDedupRows();
		}
		else
		{
			VScalePills.SetOptions(new string[3] { "2x", "3x", "4x" });
			VScalePills.Select(0);
			VModelPills.SetOptions(new string[] { "通用", "动漫", "细节", "动漫轻量" });
			VModelPills.Select(AppSettings.VideoModel);
			VModelPills.SelectionChanged += delegate
			{
				AppSettings.VideoModel = VModelPills.SelectedIndex;
			};
		}
		ShowHistoryHint();
		// 统一做一次 Design V2 视觉精修（卡片/按钮/说明文字/滚动/弹层/原生 Picker 替换）。
		ApplyDesignV2Polish();
		ApplyListCardHeight();
		void ApplyInterpRows()
		{
			// 补帧页没有「关」档:进页就是补帧任务,转场判定始终可用。
			UiState.Set(VSceneCutRow, true);
			bool on2 = VSceneCutCheck.IsToggled;
			UiState.Set(VSceneCutSlider, on2);
		}
		void UpdateDedupRows()
		{
			// 去除重复帧仅挂在视频补帧页,不支持不补帧单独去重。
			DedupNeedInterp.IsVisible = false;
			bool on = DedupPills.SelectedIndex != 0;
			int mode = DedupModePills.SelectedIndex;
			bool isAnime = on && mode == 1;
			bool isManual = on && mode == 2;
			int algo = DedupAlgoPills.SelectedIndex;
			DedupModeRow.IsVisible = on;
			DedupSmartRow.IsVisible = on && mode == 0;
			DedupAnimeRow.IsVisible = isAnime;
			if (DedupPhaseAlignAnimeRow != null)
			{
				DedupPhaseAlignAnimeRow.IsVisible = isAnime;
			}
			DedupAlgoRow.IsVisible = isManual;
			DedupSampleRows.IsVisible = isManual && algo == 0;
			DedupFpsRow.IsVisible = false;
			DedupFpsInputRow.IsVisible = isManual && algo == 0;
			if (DedupPhaseAlignManualRow != null)
			{
				DedupPhaseAlignManualRow.IsVisible = isManual && algo == 0;
			}
			DedupSsimRows.IsVisible = isManual && algo == 1;
			if (DedupMpRows != null)
			{
				DedupMpRows.IsVisible = isManual && algo == 2;
			}
			if (DedupSceneRows != null)
			{
				DedupSceneRows.IsVisible = isManual && algo == 3;
			}
			string hint = (!on) ? "" : (mode switch
			{
				0 => "自动识别画面节奏；连续运动时后续仍逐帧监测重复帧，只在出现重复时去除；保守、均衡、激进调节门槛与力度。",
				1 => AnimeHint(),
				_ => algo switch
				{
					1 => "先按帧差筛选，再验证画面结构是否相似，可保护局部微动。",
					2 => "将画面按 8×8 分块比较，可调变化判线、相似判线和重复比例。",
					3 => "按整幅画面的差异判断是否重复，阈值越低保留的帧越多。",
					_ => "按填写的内容帧率均匀采样（24 fps 一拍二填 12，一拍三填 8），采样点之间的小动作可能丢失。"
				}
			});
			DedupModeHint.Text = hint;
			DedupModeHint.IsVisible = on;
			if (DedupRiskHint != null)
			{
				DedupRiskHint.IsVisible = on;
			}
		}
	}

	/// <summary>
	/// 将去除重复帧卡片的二级选项、开关、滑块与重置按钮 1:1 对齐电脑免费版（不增不减）。
	/// </summary>
	private void BuildAlignedDedupControls()
	{
		if (DedupCard?.Content is not VerticalStackLayout stack)
		{
			return;
		}
		// 移除手机版私自多加的 8/12/15/24/自定义 预设胶囊行，改为直接浮点输入
		DedupFpsRow.IsVisible = false;
		DedupSampleRows.Children.Remove(DedupFpsRow);
		foreach (Label lbl in DedupFpsInputRow.Children.OfType<Label>())
		{
			lbl.Text = "内容帧率";
		}
		DedupFpsEntry.Text = "12";
		DedupFpsEntry.Placeholder = "如 12";
		DedupFpsEntry.Keyboard = Keyboard.Numeric;
		DedupFpsInputRow.IsVisible = true;

		// 动漫模式：相位自动对齐(网格模式)开关（默认开，与手动模式双向同步）
		(DedupPhaseAlignAnimeRow, DedupPhaseAlignAnimeCheck) = MakeDedupToggleRow("相位自动对齐(网格模式)", true);
		DedupPhaseAlignAnimeCheck.Toggled += delegate(object? _, ToggledEventArgs e)
		{
			SyncPhaseAlignChecks(e.Value);
		};
		int animeIdx = stack.Children.IndexOf(DedupAnimeRow);
		if (animeIdx >= 0)
		{
			stack.Children.Insert(animeIdx + 1, DedupPhaseAlignAnimeRow);
		}

		// 手动-内容帧率采样：相位自动对齐(网格模式)开关（默认开，与动漫模式双向同步）
		(DedupPhaseAlignManualRow, DedupPhaseAlignManualCheck) = MakeDedupToggleRow("相位自动对齐(网格模式)", true);
		DedupPhaseAlignManualCheck.Toggled += delegate(object? _, ToggledEventArgs e)
		{
			SyncPhaseAlignChecks(e.Value);
		};
		DedupSampleRows.Children.Add(DedupPhaseAlignManualRow);

		// 手动-帧差+SSIM 精确去重：给差异快筛/相似度阈值补重置按钮 + 微动防线开关（默认开）
		DedupSsimRows.Children.Clear();
		DedupSadSlider.Title = "差异快筛";
		DedupSadSlider.Minimum = 0.5;
		DedupSadSlider.Maximum = 10.0;
		DedupSadSlider.Value = 3.0;
		DedupSadSlider.Decimals = 1;
		DedupSsimRows.Children.Add(MakeSliderWithResetRow(DedupSadSlider, 3.0, "重置差异快筛"));

		DedupSsimSlider.Title = "相似度阈值";
		DedupSsimSlider.Minimum = 0.90;
		DedupSsimSlider.Maximum = 0.999;
		DedupSsimSlider.Value = 0.97;
		DedupSsimSlider.Decimals = 3;
		DedupSsimRows.Children.Add(MakeSliderWithResetRow(DedupSsimSlider, 0.97, "重置相似度阈值"));

		(DedupProtectSmallMotionRow, DedupProtectSmallMotionCheck) = MakeDedupToggleRow("微动防线(防口型/眨眼误删)", true);
		DedupProtectSmallMotionRow.IsVisible = true;
		DedupSsimRows.Children.Add(DedupProtectSmallMotionRow);

		// 手动-重复帧检测（mpdecimate）：变化判线(4~24 默12)、相似判线(2~10 默5)、重复比例(0.1~0.6 默0.33) + 重置按钮
		DedupMpRows = new VerticalStackLayout
		{
			Spacing = 2.0,
			IsVisible = false
		};
		DedupHiSlider = new SlideRow { Title = "变化判线", Minimum = 4.0, Maximum = 24.0, Value = 12.0, Decimals = 0 };
		DedupLoSlider = new SlideRow { Title = "相似判线", Minimum = 2.0, Maximum = 10.0, Value = 5.0, Decimals = 0 };
		DedupFracSlider = new SlideRow { Title = "重复比例", Minimum = 0.1, Maximum = 0.6, Value = 0.33, Decimals = 2 };
		DedupMpRows.Children.Add(MakeSliderWithResetRow(DedupHiSlider, 12.0, "重置变化判线"));
		DedupMpRows.Children.Add(MakeSliderWithResetRow(DedupLoSlider, 5.0, "重置相似判线"));
		DedupMpRows.Children.Add(MakeSliderWithResetRow(DedupFracSlider, 0.33, "重置重复比例"));
		stack.Children.Add(DedupMpRows);

		// 手动-画面变化阈值（scene）：变化阈值(0.001~0.5 默0.01) + 重置按钮
		DedupSceneRows = new VerticalStackLayout
		{
			Spacing = 2.0,
			IsVisible = false
		};
		DedupSceneSlider = new SlideRow { Title = "变化阈值", Minimum = 0.001, Maximum = 0.5, Value = 0.01, Decimals = 3 };
		DedupSceneRows.Children.Add(MakeSliderWithResetRow(DedupSceneSlider, 0.01, "重置变化阈值"));
		stack.Children.Add(DedupSceneRows);

		// 底部统一微动提示（去重开启时显示）
		DedupRiskHint = new Label
		{
			Text = "口型、眨眼等细微动作可能被删。",
			FontSize = DesignV2.FontCaption,
			LineBreakMode = LineBreakMode.WordWrap,
			IsVisible = false,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		};
		DesignV2.BindText(DedupRiskHint, "TextTertiary");
		stack.Children.Add(DedupRiskHint);
	}

	private void SyncPhaseAlignChecks(bool value)
	{
		if (_syncingPhaseAlign)
		{
			return;
		}
		_syncingPhaseAlign = true;
		try
		{
			if (DedupPhaseAlignAnimeCheck != null && DedupPhaseAlignAnimeCheck.IsToggled != value)
			{
				DedupPhaseAlignAnimeCheck.IsToggled = value;
			}
			if (DedupPhaseAlignManualCheck != null && DedupPhaseAlignManualCheck.IsToggled != value)
			{
				DedupPhaseAlignManualCheck.IsToggled = value;
			}
		}
		finally
		{
			_syncingPhaseAlign = false;
		}
	}

	private static (Grid row, Switch toggle) MakeDedupToggleRow(string title, bool defaultChecked)
	{
		Grid row = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 8.0,
			MinimumHeightRequest = MinRowHeight,
			IsVisible = false
		};
		Switch toggle = new Switch
		{
			IsToggled = defaultChecked,
			VerticalOptions = LayoutOptions.Center,
			HorizontalOptions = LayoutOptions.End,
			MinimumHeightRequest = MinRowHeight,
			HeightRequest = MinRowHeight
		};
		toggle.SetValue(SemanticProperties.DescriptionProperty, title);
		Label label = new Label
		{
			Text = title,
			FontSize = DesignV2.FontBody,
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Center,
			VerticalTextAlignment = TextAlignment.Center,
			MinimumHeightRequest = MinRowHeight,
			LineBreakMode = LineBreakMode.WordWrap
		};
		DesignV2.BindText(label, "TextPrimary");
		Grid.SetColumn(label, 0);
		Grid.SetColumn(toggle, 1);
		row.Children.Add(label);
		row.Children.Add(toggle);
		AttachLabelToggle(row, toggle);
		return (row, toggle);
	}

	private static Grid MakeSliderWithResetRow(SlideRow slider, double defaultValue, string resetDescription)
	{
		Grid row = new Grid
		{
			ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)),
			ColumnSpacing = 8.0,
			MinimumHeightRequest = MinRowHeight
		};
		Button resetBtn = new Button
		{
			Text = "重置",
			FontSize = 12.0,
			HeightRequest = 32.0,
			WidthRequest = 48.0,
			Padding = new Thickness(0.0),
			CornerRadius = 10,
			BorderWidth = 1.0,
			VerticalOptions = LayoutOptions.Center
		};
		resetBtn.SetDynamicResource(VisualElement.BackgroundColorProperty, "Surface2");
		resetBtn.SetDynamicResource(Button.TextColorProperty, "TextSecondary");
		resetBtn.SetDynamicResource(Button.BorderColorProperty, "HairlineSoft");
		resetBtn.SetValue(SemanticProperties.DescriptionProperty, resetDescription);
		DesignV2.AttachPressFeedback(resetBtn);
		resetBtn.Clicked += delegate
		{
			slider.Value = defaultValue;
		};
		Grid.SetColumn(slider, 0);
		Grid.SetColumn(resetBtn, 1);
		row.Children.Add(slider);
		row.Children.Add(resetBtn);
		return row;
	}

	private bool TryParseDedupFps(out double fps)
	{
		fps = 0.0;
		string raw = (DedupFpsEntry?.Text ?? "").Trim();
		if (raw.Length == 0)
		{
			return false;
		}
		if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed))
		{
			return false;
		}
		if (double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed <= 0.01)
		{
			return false;
		}
		fps = parsed;
		return true;
	}

	private async void DedupFpsEntry_Focused(object sender, FocusEventArgs e)
	{
		try
		{
			// 等软键盘完成弹出/页面缩放后再滚，避免刚滚完又被系统顶回去。
			await Task.Delay(260);
			if (DedupFpsEntry != null && DedupFpsEntry.IsFocused && ParamScroll != null)
			{
				await ParamScroll.ScrollToAsync(DedupFpsEntry, ScrollToPosition.Center, true);
			}
		}
		catch
		{
		}
	}

	private void DedupFpsEntry_Completed(object sender, EventArgs e)
	{
		try
		{
			DedupFpsEntry?.Unfocus();
		}
		catch
		{
		}
	}

	private static string CompactName(string name, int maxChars = 44)
	{
		if (string.IsNullOrEmpty(name) || name.Length <= maxChars)
		{
			return name ?? "";
		}
		// 中间省略：保留开头和扩展名/尾号，比单纯 TailTruncation 更容易辨认是哪一个文件。
		int keep = Math.Max(12, maxChars - 1);
		int head = keep * 2 / 3;
		int tail = keep - head;
		return name.Substring(0, head) + "…" + name.Substring(name.Length - tail);
	}

	private void SelectItem_Tapped(object sender, TappedEventArgs e)
	{
		if (!(e.Parameter is VideoItem videoItem))
		{
			return;
		}
		foreach (VideoItem item in _items)
		{
			item.IsSelected = item == videoItem;
		}
		RefreshVideoInfo();
	}

	private double SrcFpsForHint()
	{
		double? num = CurrentItem()?.Fps;
		if (!num.HasValue || !(num.GetValueOrDefault() > 1.0))
		{
			return 30.0;
		}
		return num.Value;
	}

	private string AnimeHint()
	{
		double num = SrcFpsForHint();
		int idx = Math.Clamp(DedupAnimePills.SelectedIndex, 0, AnimeDiv.Length - 1);
		double div = AnimeDiv[idx];
		double target = num / div;
		return $"按源 {num:0.#}fps 换算：{AnimeNames[idx]}约 {target:0.##}fps（每幅画面连续 {div:0.#} 帧）。";
	}

	private VideoItem? CurrentItem()
	{
		VideoItem videoItem = _items.FirstOrDefault((VideoItem i) => i.IsSelected);
		if (videoItem == null)
		{
			if (_items.Count != 1)
			{
				return null;
			}
			videoItem = _items[0];
		}
		return videoItem;
	}

	private void RefreshVideoInfo()
	{
		ApplyListCardHeight();
		if (_items.Count == 0)
		{
			VideoInfoCard.IsVisible = false;
			return;
		}
		VideoInfoCard.IsVisible = true;
		VideoItem videoItem = CurrentItem();
		if (videoItem != null)
		{
			// 长文件名中间省略，保留扩展名；卡片最多 6 行，不把参数区顶下去。
			VideoInfoText.Text = $"{(videoItem.IsSelected ? "▶ " : "")}{CompactName(videoItem.Name)}\n时长 {videoItem.DurSec:0.0} 秒 · {videoItem.Width}×{videoItem.Height} · {videoItem.Fps:0.#}fps" + (videoItem.IsVfr ? " · ⚠ 可变帧率(VFR)" : "") + ((_items.Count > 1) ? $"\n(共 {_items.Count} 个,点击列表项可切换查看)" : "");
			if (IsInterpPage && DedupPills?.SelectedIndex != 0 && DedupModePills?.SelectedIndex == 1 && DedupModeHint != null)
			{
				DedupModeHint.Text = AnimeHint();
			}
			return;
		}
		double num = 0.0;
		int num2 = 0;
		foreach (VideoItem item in _items)
		{
			num += item.DurSec;
			if (item.IsVfr)
			{
				num2++;
			}
		}
		VideoItem videoItem2 = _items[0];
		VideoInfoText.Text = $"已选 {_items.Count} 个视频 · 总时长 {num:0.0} 秒\n示例:{CompactName(videoItem2.Name)} · {videoItem2.Width}×{videoItem2.Height} · {videoItem2.Fps:0.#}fps\n" + ((num2 > 0) ? $"⚠ {num2} 个为可变帧率(VFR)\n" : "均为固定帧率(CFR)\n") + "点击列表中的任意视频可查看详情";
	}

	private void SetPickHint(string text)
	{
		try
		{
			if (_pickHint != null && _pickHint.Text != text)
			{
				_pickHint.Text = text;
			}
		}
		catch
		{
		}
	}

	private async void PickVideoBtn_Clicked(object sender, EventArgs e)
	{
		// 防连点:系统选片器是异步的,连点会开出两个选片器、同一个视频被加两遍。
		if (_picking)
		{
			return;
		}
		_picking = true;
		PickVideoBtn.IsEnabled = false;
		RestoreRunControls(force: true);
		SetPickHint("正在打开相册…");
		AppDebug.LogAction("视频页:选择视频");
		try
		{
			IEnumerable<FileResult> enumerable = await FilePicker.Default.PickMultipleAsync(new PickOptions
			{
				PickerTitle = "选择视频",
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					[DevicePlatform.Android] = new string[1] { "video/*" },
					[DevicePlatform.iOS] = new string[1] { "public.movie" },
					[DevicePlatform.WinUI] = new string[3] { ".mp4", ".mkv", ".mov" }
				})
			});
			if (enumerable == null)
			{
				return;
			}
			List<FileResult> files = enumerable.ToList();
			if (files.Count == 0)
			{
				return;
			}
			int added = 0;
			int skipped = 0;
			for (int index = 0; index < files.Count; index++)
			{
				FileResult item2 = files[index];
				SetPickHint($"正在导入视频 {index + 1}/{files.Count}…");
				string given = item2.FileName ?? "";
				string src;
				VideoItem item;
				try
				{
					src = System.IO.Path.Combine(FileSystem.CacheDirectory, $"vid_{Guid.NewGuid():N}{System.IO.Path.GetExtension(given)}");
					using (Stream s = await item2.OpenReadAsync())
					{
						using FileStream d = File.Create(src);
						await s.CopyToAsync(d);
					}
					item = new VideoItem
					{
						Path = src,
						DisplayName = given
					};
					_items.Add(item);
					added++;
				}
				catch (Exception ex)
				{
					skipped++;
					AppDebug.Log($"⚠ 这个文件没能加入队列: {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
					continue;
				}
				_ = Task.Run(async delegate
				{
					await _metaProbeGate.WaitAsync();
					MediaMetadataRetriever mediaMetadataRetriever = null;
					try
					{
						mediaMetadataRetriever = new MediaMetadataRetriever();
						mediaMetadataRetriever.SetDataSource(src);
						string s2 = mediaMetadataRetriever.ExtractMetadata(MetadataKey.Duration) ?? "?";
						int result;
						int w = (int.TryParse(mediaMetadataRetriever.ExtractMetadata(MetadataKey.VideoWidth), out result) ? result : 0);
						int result2;
						int h = (int.TryParse(mediaMetadataRetriever.ExtractMetadata(MetadataKey.VideoHeight), out result2) ? result2 : 0);
						double srcFps = VideoService.ProbeMediaAsync(src).GetAwaiter().GetResult()
							.fps;
						if (srcFps <= 0.0)
						{
							srcFps = 30.0;
						}
						bool isVfr = VideoService.DetectVfr(src);
						double result3;
						double sec = (double.TryParse(s2, out result3) ? (result3 / 1000.0) : 0.0);
						string text = null;
						using (Bitmap bitmap = mediaMetadataRetriever.GetFrameAtTime(0L))
						{
							if (bitmap != null && bitmap.Width > 0 && bitmap.Height > 0)
							{
								int num = 240;
								int num2 = Math.Max(1, bitmap.Height * num / bitmap.Width);
								using Bitmap bitmap2 = Bitmap.CreateScaledBitmap(bitmap, num, num2, true);
								text = System.IO.Path.Combine(FileSystem.CacheDirectory, $"thumb_{Guid.NewGuid():N}.png");
								using MemoryStream memoryStream = new MemoryStream();
								bitmap2.Compress(Bitmap.CompressFormat.Png, 100, memoryStream);
								File.WriteAllBytes(text, memoryStream.ToArray());
							}
						}
						ImageSource thumb = ((text != null) ? ImageSource.FromFile(text) : null);
						MainThread.BeginInvokeOnMainThread(delegate
						{
							if (thumb != null)
							{
								item.Thumb = thumb;
							}
							item.DurSec = sec;
							item.Width = w;
							item.Height = h;
							item.Fps = srcFps;
							item.IsVfr = isVfr;
							RefreshVideoInfo();
						});
					}
					catch (Exception ex2)
					{
						AppDebug.Log($"⚠ 读取视频信息失败: {ex2.GetType().Name}: {ex2.Message.Split('\n')[0]}");
					}
					finally
					{
						try
						{
							mediaMetadataRetriever?.Release();
						}
						catch
						{
						}
						try
						{
							_metaProbeGate.Release();
						}
						catch
						{
						}
					}
				});
			}
			if (added > 0)
			{
				VideoPlaceholder.IsVisible = false;
				VideoList.IsVisible = true;
				// 「开始」能不能点不在这里定:finally 里统一走 RestoreRunControls,
				// 免得另一个页面正占着队列时,这里把按钮无条件点亮。
			}
			RefreshVideoInfo();
			try
			{
				VideoList.Opacity = 0.0;
				await VideoList.FadeTo(1.0, 160u, Easing.CubicOut);
			}
			catch
			{
			}
			if (skipped > 0)
			{
				await DisplayAlert("部分文件未加入", $"{skipped} 个文件读不出来,已跳过;成功加入 {added} 个。", "确定");
			}
		}
		catch (Exception ex3)
		{
			await DisplayAlert("操作失败", "选择视频失败: " + ex3.Message, "确定");
		}
		finally
		{
			// 选片结束(成功/取消/异常都一样)解闸;按钮状态按队列真实情况恢复,
			// 期间另一页可能已经占用了队列,这里不能再无条件把「开始」点亮。
			_picking = false;
			SetPickHint(DefaultPickHint);
			RestoreRunControls(force: true);
		}
	}

	private async void RunBtn_Clicked(object sender, EventArgs e)
	{
		// 防连点:从这里到 _batchRunning 置位之间还隔着 Pro 确认框、通知权限请求等多处 await,
		// 没有这道闸门时双击「开始」会连着弹两个确认框、把同一批视频入队两遍。
		if (_starting)
		{
			return;
		}
		if (_exporting)
		{
			return;
		}
		_starting = true;
		RunBtn.IsEnabled = false;
		try
		{
			AppDebug.LogAction($"{JobKindName}页:开始处理");
			try
			{
				if (DedupFpsEntry != null && DedupFpsEntry.IsFocused)
				{
					DedupFpsEntry.Unfocus();
				}
			}
			catch
			{
			}
			if (_items.Count == 0)
			{
				return;
			}
			if (_batchRunning)
			{
				await DisplayAlert("提示", "本页任务还在处理,请先等它结束或点停止。", "确定");
				return;
			}
			if (JobHost.Busy || VideoJobQueue.IsBusy || VideoJobQueue.PendingCount > 0)
			{
				await DisplayAlert("提示", "另一个任务正在运行或排队(可能是另一页的视频任务或图片放大),等它结束或停止后才能开始。", "确定");
				return;
			}
			if (!NativeProbe.Ready(out string why))
			{
				StatusBox.IsVisible = true;
				Status.Text = why;
				return;
			}
			// 开始前复核 ALH:设置可能被改过,或这台机器本来就没有 libalhift.so。
			// 不拦的话每对帧都会悄悄退化成源帧,用户只会觉得"补帧没生效"。
			if (IsInterpPage && AppSettings.InterpEngine == 1 && !NativeProbe.HasAlh)
			{
				AppSettings.InterpEngine = 0;
				UpdateInterpCfgUi();
				AppDebug.Log("⚠ 开始前复核:本机缺少 ALH 光流原生库,补帧引擎已回退 RIFE");
			}
			// Pro 档画质最好但最慢、最吃内存:机型偏弱时先问一句,别让用户把慢当成卡死。
			if (IsInterpPage && AppSettings.InterpEngine == 1 && Math.Clamp(AppSettings.AlhTier, 0, 2) == 2 && !DeviceCapabilities.CanRunAlhPro)
			{
				bool keepPro = await DisplayAlert("Pro 档较占内存", "Pro 会修补遮挡区域，处理时间较长。内存不足时系统可能中止任务。\n\n改用标准档会保存该选择，返回也会改用标准档。", "继续用 Pro", "改用标准档");
				if (!keepPro)
				{
					AppSettings.AlhTier = 1;
					UpdateInterpCfgUi();
					AppDebug.LogAction("视频补帧页:Pro 档内存确认 → 改用标准档");
				}
			}
			if (IsInterpPage && DedupPills.SelectedIndex != 0 && DedupModePills.SelectedIndex == 2 && DedupAlgoPills.SelectedIndex == 0 && !TryParseDedupFps(out _))
			{
				await DisplayAlert("无法开始", "内容帧率未填写或格式不正确，请输入大于 0 的数字（例如 24 fps 一拍二填 12）。", "确定");
				return;
			}
			// 独立作业构造:每个视频都构造成本页面唯一的一种作业(补帧 或 超分),先全部校验再入队。
			List<VideoJobSpec> specs = new List<VideoJobSpec>(_items.Count);
			foreach (VideoItem item in _items)
			{
				VideoJobSpec spec = BuildJobSpec(item.Path);
				string invalid = spec.Validate();
				if (invalid.Length > 0)
				{
					await DisplayAlert("无法开始", invalid, "确定");
					return;
				}
				specs.Add(spec);
			}
			if (!IsInterpPage)
			{
				var adjustments = new List<string>();
				for (int i = 0; i < specs.Count; i++)
				{
					var spec = specs[i];
					try
					{
						spec.UpscalePlan = await Task.Run(async () =>
						{
							var size = MediaFrameIO.ProbeSize(spec.InputPath);
							var media = await VideoService.ProbeMediaAsync(spec.InputPath).ConfigureAwait(false);
							int fps = media.fps > 0 ? Math.Max(1, (int)Math.Round(media.fps)) : 30;
							int model = spec.UpscaleModel < 0 ? UpscaleService.VideoModelIndex : spec.UpscaleModel;
							return VideoService.PrepareUpscale(size.w, size.h, spec.UpscaleScale, model, fps, spec.VideoCodec);
						});
						if (spec.UpscalePlan.NeedsApproval)
							adjustments.Add(_items[i].Name + "\n" + spec.UpscalePlan.Adjustment);
					}
					catch (InvalidOperationException ex)
					{
						if (specs.Count > 1) continue; // The queue reports this item independently.
						await DisplayAlert("无法开始超分", ex.Message, "确定");
						return;
					}
				}
				if (adjustments.Count > 0 && !await DisplayAlert("确认超分尺寸",
					string.Join("\n\n", adjustments.Distinct()) + "\n\n保留原片帧数和时长。仅对本次任务生效。",
					"按以上尺寸处理", "返回调整")) return;
			}
			await JobHost.EnsureNotifyPermissionAsync();
			if (JobHost.Busy || VideoJobQueue.IsBusy || VideoJobQueue.PendingCount > 0) return;
			await GallerySaver.PrepareAsync();
			if (JobHost.Busy || VideoJobQueue.IsBusy || VideoJobQueue.PendingCount > 0) return;
			var inputs = _items.ToArray();
			_jobItems.Clear();
			_activeJobIds.Clear();
			foreach (var item in inputs)
			{
				item.Result = null;
				item.Status = "排队中";
				item.StatusColor = DesignV2.TextTertiary;
			}
			AppDebug.Clear();
			AppDebug.LogSessionHeader("视频处理 · " + JobKindName);
			AppDebug.Log($"=== {JobKindName}批量入队: {_items.Count} 个 ===");
			_sw = Stopwatch.StartNew();
			_eta.Reset();
			_lastMsg = "排队中…";
			_itemTotal = _items.Count;
			_itemNo = 0;
			_cancelRequested = false;
			_batchRunning = true;
			ScreenKeeper.Begin();
			VideoJobQueue.Changed -= OnQueueChanged;
			VideoJobQueue.Changed += OnQueueChanged;
			Busy.IsVisible = true;
			Busy.IsRunning = true;
			RunBtn.IsVisible = false;
			PickVideoBtn.IsEnabled = false;
			RunCtlBar.IsVisible = true;
			PauseBtn.Text = "暂停";
			StatusBox.IsVisible = true;
			SetLogVisible(AppSettings.ShowLogPanel);
			LockHint.IsVisible = true;
			Status.Text = $"已加入队列 · {_items.Count} 个";
			_timer = base.Dispatcher.CreateTimer();
			_timer.Interval = TimeSpan.FromSeconds(1.0);
			_timer.Tick += delegate
			{
				if (_batchTask?.IsCompleted == true) { ScheduleQueueRefresh(); return; }
				if (_exporting && !_cancelRequested) Status.Text = JobHost.Msg;
				else RefreshStatusText();
			};
			_timer.Start();
			var source = _batchSource = new CancellationTokenSource();
			_batchTask = MediaBatch.Start(JobKindName, true, source, async (publisher, token) =>
			{
				var results = await VideoJobQueue.EnqueueBatchAsync(
					specs,
					jobs => MainThread.BeginInvokeOnMainThread(() =>
					{
						if (_batchSource != source) return;
						for (int i = 0; i < jobs.Length; i++) _jobItems[jobs[i].Id] = inputs[i];
						ScheduleQueueRefresh();
					}),
					token,
					async (job, index, total, saveCt) =>
					{
						int pct = index + 1 >= total ? 99 : Math.Min(98, (index + 1) * 100 / total);
						await publisher.PublishAsync(job.OutputPath, saveCt, index, total, pct).ConfigureAwait(false);
						try { File.Delete(job.OutputPath); } catch { }
					}).ConfigureAwait(false);
				return (results.Count(x => x.State == VideoJobState.Failed), results.Count(x => x.State == VideoJobState.Canceled));
			});
			_ = _batchTask.ContinueWith(_ => ScheduleQueueRefresh(), TaskScheduler.Default);
			ApplyQueueSnapshot();
		}
		catch (Exception ex)
		{
			if (_batchTask != null) { _batchSource?.CancelAsync(); ScheduleQueueRefresh(); }
			else
			{
				_batchRunning = false;
				_batchSource?.Dispose();
				_batchSource = null;
				_timer?.Stop();
				ScreenKeeper.End();
				Busy.IsVisible = Busy.IsRunning = false;
			}
			AppDebug.LogException($"{JobKindName}页:开始处理失败", ex);
			try
			{
				await DisplayAlert("无法开始", "开始处理失败:" + ex.Message.Split('\n')[0], "确定");
			}
			catch
			{
			}
		}
		finally
		{
			_starting = false;
			// 无论这次点击走到哪一步(入队成功/被拦下/弹窗被关掉),按钮都按队列真实状态恢复,
			// 不会出现「点过取消就再也点不动」或「处理中还能再点一次」。
			RestoreRunControls(force: true);
		}
	}

	/// <summary>
	/// 后台批次持有保活范围直到相册写入完成，单条进度仍由队列报告。
	/// 队列在后台线程按约 200ms 一次的节奏上报进度；这里不再每次事件都 BeginInvoke 一个主线程回调，
	/// 而是写入单槽脏标记，主线程最多排一个 Drain。渲染占满 CPU 时旧进度帧会被自然合并，最终状态不丢。
	/// </summary>
	private void OnQueueChanged(VideoJob job)
	{
		if (job == null || !_batchRunning)
		{
			return;
		}
		ScheduleQueueRefresh();
	}

	private void ScheduleQueueRefresh()
	{
		Interlocked.Exchange(ref _queueRefreshDirty, 1);
		if (Interlocked.CompareExchange(ref _queueRefreshScheduled, 1, 0) != 0)
		{
			return;
		}
		try
		{
			MainThread.BeginInvokeOnMainThread(DrainQueueRefresh);
		}
		catch
		{
			Interlocked.Exchange(ref _queueRefreshScheduled, 0);
		}
	}

	private void DrainQueueRefresh()
	{
		try
		{
			if (Interlocked.Exchange(ref _queueRefreshDirty, 0) != 0 && _batchRunning)
			{
				ApplyQueueSnapshot();
				if (_batchRunning) LogTail.Append(LogScroll, LogLabel);
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogD("视频页刷新失败(已忽略): " + ex.Message.Split('\n')[0]);
		}
		finally
		{
			Interlocked.Exchange(ref _queueRefreshScheduled, 0);
			// 若在刷新期间又来了新事件（尤其是最后一个完成事件），再补排一次，保证不丢最终状态。
			if (Volatile.Read(ref _queueRefreshDirty) != 0 && _batchRunning)
			{
				ScheduleQueueRefresh();
			}
		}
	}

	/// <summary>把队列里本页作业的状态/进度同步到列表项、进度条与状态栏。</summary>
	private void ApplyQueueSnapshot()
	{
		if (!_batchRunning)
		{
			return;
		}
		int total = _jobItems.Count;
		int done = 0;
		int failed = 0;
		int stopped = 0;
		int active = 0;
		int runningIndex = 0;
		VideoJob running = null;
		_activeJobIds.Clear();
		foreach (KeyValuePair<string, VideoItem> pair in _jobItems)
		{
			VideoItem item = pair.Value;
			VideoJob job = VideoJobQueue.Find(pair.Key);
			if (job == null)
			{
				item.Status = "已结束";
				item.StatusColor = DesignV2.TextTertiary;
				stopped++;
				continue;
			}
			if (job.IsActive)
			{
				active++;
				_activeJobIds.Add(pair.Key);
			}
			switch (job.State)
			{
			case VideoJobState.Queued:
				item.Status = "排队中";
				item.StatusColor = DesignV2.TextTertiary;
				break;
			case VideoJobState.Running:
				item.Status = $"处理中 {job.Progress}%";
				item.StatusColor = DesignV2.Warning;
				running = job;
				runningIndex = _items.IndexOf(item) + 1;
				break;
			case VideoJobState.Paused:
				item.Status = $"已暂停 {job.Progress}%";
				item.StatusColor = DesignV2.Warning;
				running = job;
				runningIndex = _items.IndexOf(item) + 1;
				break;
			case VideoJobState.Completed:
				item.Status = "完成";
				item.StatusColor = DesignV2.TextPrimary;
				done++;
				break;
			case VideoJobState.Failed:
				item.Status = "失败 " + (!string.IsNullOrEmpty(job.Error) ? job.Error : (job.Message ?? job.StateName));
				item.StatusColor = DesignV2.Danger;
				failed++;
				break;
			default:
				item.Status = job.StateName;
				item.StatusColor = DesignV2.TextTertiary;
				stopped++;
				break;
			}
		}
		if (runningIndex > 0)
		{
			_itemNo = runningIndex;
		}
		int finished = done + failed + stopped;
		double runningPart = ((running != null) ? ((double)running.Progress / 100.0) : 0.0);
		AnimateProgress((total > 0) ? Math.Min(1.0, ((double)finished + runningPart) / (double)total) : 0.0);
		if (running != null && !string.IsNullOrEmpty(running.Message))
		{
			_lastMsg = running.Message;
		}
		else if (active > 0)
		{
			_lastMsg = "排队中…";
		}
		RefreshStatusText();
		if (_batchTask?.IsCompleted == true)
		{
			var result = _batchTask.IsCompletedSuccessfully ? _batchTask.Result : new BatchResult("处理失败，请查看日志", 0, 1, 0);
			FinishBatch(result);
		}
		else if (active == 0 && _batchRunning) Status.Text = JobHost.Msg;
	}

	private void FinishBatch(BatchResult result)
	{
		if (!_batchRunning) return;
		int done = result.Done, failed = result.Failed, stopped = result.Stopped;
		_batchSource?.Dispose();
		_batchSource = null;
		_batchTask = null;
		_batchRunning = false;
		_cancelRequested = false;
		_timer?.Stop();
		_timer = null;
		JobPause.Reset();
		JobHost.SetEta("");
		VideoJobQueue.Changed -= OnQueueChanged;
		ScreenKeeper.End();
		Busy.IsVisible = false;
		Busy.IsRunning = false;
		RunBtn.IsVisible = true;
		RunBtn.IsEnabled = true;
		PickVideoBtn.IsEnabled = true;
		RunCtlBar.IsVisible = false;
		StopOverlay.IsVisible = false;
		PauseBtn.Text = "暂停";
		// 停止过程中把这两个按钮置过灰,批量结束后必须还原,否则下一轮任务只剩半个控制条。
		PauseBtn.IsEnabled = true;
		CancelBtn.Text = "停止";
		CancelBtn.IsEnabled = true;
		LockHint.IsVisible = false;
		AnimateProgress(1.0);
		Status.Text = (failed > 0 ? "⚠ " : stopped > 0 ? "" : "✅ ") + $"完成 {done} 个" + ((failed > 0) ? $",失败 {failed} 个(原因见下方日志)" : "") + ((stopped > 0) ? $",已停止 {stopped} 个" : "") + $" · 用时 {_sw.Elapsed.TotalSeconds:0} 秒";
		LogTail.Finish(LogScroll, LogLabel);
		try
		{
			AppDebug.Log($"===== {JobKindName}批量结束: 成功 {done} · 失败 {failed} · 停止 {stopped} · 共 {_items.Count} 个 · 总耗时 {_sw.Elapsed.TotalSeconds:0.##} 秒 =====");
		}
		catch
		{
		}
		Status.Text = result.Message;
		if (done > 0 || failed > 0) ShowResult(failed > 0 ? "处理结果" : "导出完成", result.Message);
	}

	/// <summary>
	/// 页面唯一的作业构造点:按页面类型产出单一作业(补帧 或 超分)。
	/// 参数与校验直接使用 02 的 <see cref="VideoJobSpec"/>;
	/// 超分页不携带补帧/去重参数,补帧页不携带超分/增强参数。
	/// </summary>
	private VideoJobSpec BuildJobSpec(string inputPath)
	{
		if (IsInterpPage)
		{
			double dedupFps = TryParseDedupFps(out double parsedFps) ? Math.Clamp(parsedFps, 1.0, 120.0) : 12.0;
			VideoJobSpec spec = VideoJobSpec.CreateInterp(inputPath, 2 + Math.Clamp(IVScalePills.SelectedIndex, 0, 2));
			// 引擎与档位按入队瞬间做快照:入队后再改设置不会连带改掉已排队的作业。
			spec.InterpEngine = ((AppSettings.InterpEngine == 1) ? 1 : 0);
			spec.AlhTier = Math.Clamp(AppSettings.AlhTier, 0, 2);
			spec.RifeModel = AppSettings.InterpModel;
			int quality = AppSettings.RifeQualityIndex;
			spec.RifeQuality = quality == 1 ? 1 : 0;
			spec.RifeHalfResFlow = quality == 2 ? 1 : 0;
			spec.SceneCutEnabled = VSceneCutCheck.IsToggled;
			spec.SceneCut = (int)VSceneCutSlider.Value;
			spec.Dedup = (DedupPills.SelectedIndex != 0);
			spec.DedupLevel = DedupModePills.SelectedIndex;
			spec.DedupSmart = DedupSmartPills.SelectedIndex switch { 0 => 2, 1 => 0, _ => 1 };
			spec.DedupAnime = DedupAnimePills.SelectedIndex;
			spec.DedupFps = dedupFps;
			spec.DedupAlgo = DedupAlgoPills.SelectedIndex;
			spec.DedupPhaseAlign = DedupPhaseAlignAnimeCheck?.IsToggled ?? true;
			spec.DedupSadThr = DedupSadSlider.Value;
			spec.DedupSsimThr = DedupSsimSlider.Value;
			spec.DedupProtectSmallMotion = DedupProtectSmallMotionCheck?.IsToggled ?? true;
			spec.DedupHi = (int)Math.Round(DedupHiSlider?.Value ?? 12.0);
			spec.DedupLo = (int)Math.Round(DedupLoSlider?.Value ?? 5.0);
			spec.DedupFrac = DedupFracSlider?.Value ?? 0.33;
			spec.DedupSceneThr = DedupSceneSlider?.Value ?? 0.01;
			spec.VfrMode = VfrPills.SelectedIndex;
			spec.HighQuality = (VFmtPills.SelectedIndex >= 1);
			return spec.Normalize();
		}
		VideoJobSpec upscale = VideoJobSpec.CreateUpscale(inputPath, 2 + Math.Clamp(VScalePills.SelectedIndex, 0, 2));
		upscale.UpscaleModel = VModelPills.SelectedIndex;
		upscale.VfrMode = VfrPills.SelectedIndex;
		upscale.HighQuality = (VFmtPills.SelectedIndex >= 1);
		return upscale.Normalize();
	}

	private void FinishStatus()
	{
		_timer?.Stop();
		_timer = null;
		JobHost.SetEta("");
	}

	/// <summary>进度条 220ms CubicOut 平滑推进,不再瞬跳(也不和 Handler 里的轨道配色打架)。</summary>
	private void AnimateProgress(double value)
	{
		double clamped = Math.Clamp(value, 0.0, 1.0);
		try
		{
			if (Math.Abs(ProgBar.Progress - clamped) < 0.0005)
			{
				return;
			}
			ProgBar.CancelAnimations();
			_ = ProgBar.ProgressTo(clamped, 220u, Easing.CubicOut);
		}
		catch
		{
			ProgBar.Progress = clamped;
		}
	}

	private void RefreshStatusText()
	{
		if (_cancelRequested)
		{
			return;
		}
		if (JobPause.Paused)
		{
			string value = ((_itemTotal > 1) ? $"第 {_itemNo}/{_itemTotal} 个 · " : "");
			Status.Text = $"{value}已暂停 {JobPause.PausedSeconds:0} 秒 · 点「继续」接着跑";
			return;
		}
		double totalSeconds = _sw.Elapsed.TotalSeconds;
		double pct = ProgBar.Progress * 100.0;
		_eta.Report(pct, totalSeconds);
		double? num = _eta.RemainingSeconds(totalSeconds);
		object eta;
		if (num.HasValue)
		{
			double valueOrDefault = num.GetValueOrDefault();
			if (valueOrDefault < 21600.0)
			{
				eta = $"预计 {DateTime.Now.AddSeconds(valueOrDefault):HH:mm} 完成";
				goto IL_0165;
			}
		}
		eta = "";
		goto IL_0165;
		IL_0165:
		JobHost.SetEta((string)eta);
		string gearText = JobThrottle.GearText;
		bool flag = !gearText.StartsWith("全速") || gearText.Contains("机身已热");
		string text = ((_itemTotal > 1) ? $"第 {_itemNo}/{_itemTotal} 个 · " : "");
		string text2 = ((_lastMsg.Length > 0) ? _lastMsg : "准备中…");
		object obj;
		if (num.HasValue)
		{
			double valueOrDefault2 = num.GetValueOrDefault();
			obj = ((valueOrDefault2 >= 21600.0) ? "预计完成:6 小时以上" : $"预计 {DateTime.Now.AddSeconds(valueOrDefault2):HH:mm} 完成");
		}
		else
		{
			obj = "";
		}
		string text3 = (string)obj;
		Status.Text = ((text3.Length > 0) ? (text + text2 + "\n" + text3) : (text + text2)) + (flag ? (" · " + gearText) : "");
	}

	private void OnJobChanged()
	{
		// JobHost.Report 会随进度同步触发 Changed；合并成单槽，避免每个进度都排一次主线程恢复 UI。
		if (Interlocked.Exchange(ref _jobUiPending, 1) != 0)
		{
			return;
		}
		try
		{
			MainThread.BeginInvokeOnMainThread(delegate
			{
				Interlocked.Exchange(ref _jobUiPending, 0);
				RestoreRunControls();
			});
		}
		catch
		{
			Interlocked.Exchange(ref _jobUiPending, 0);
		}
	}

	private void RestoreRunControls(bool force = false)
	{
		if (!MainThread.IsMainThread)
		{
			MainThread.BeginInvokeOnMainThread(delegate
			{
				RestoreRunControls(force);
			});
			return;
		}
		// 页面只认自己的批量任务;别处的任务(另一页的视频作业 / 图片放大)在跑时只禁用本页入口。
		bool busy = JobHost.Busy || VideoJobQueue.PendingCount > 0;
		bool mine = _batchRunning;
		if (mine)
		{
			RunCtlBar.IsVisible = true;
			RunBtn.IsVisible = false;
			RunBtn.IsEnabled = true;
			PickVideoBtn.IsEnabled = false;
			LockHint.IsVisible = true;
			LockHint.Text = "处理中:上方参数已锁定,本次不响应调整;停止后可修改";
		}
		else if (busy)
		{
			RunCtlBar.IsVisible = false;
			RunBtn.IsVisible = true;
			RunBtn.IsEnabled = false;
			PickVideoBtn.IsEnabled = !_picking && !_starting && !_exporting;
			LockHint.IsVisible = true;
			LockHint.Text = "另一个任务正在运行或排队,完成或停止后可继续";
		}
		else
		{
			RunCtlBar.IsVisible = false;
			RunBtn.IsVisible = true;
			// _starting 期间(Pro 确认框/权限请求还开着)保持置灰,避免看起来还能再点一次。
			RunBtn.IsEnabled = _items.Count > 0 && !_starting && !_picking;
			PickVideoBtn.IsEnabled = !_picking && !_starting;
			LockHint.IsVisible = false;
			LockHint.Text = "处理中:上方参数已锁定,本次不响应调整;停止后可修改";
		}
		string text = ((mine && JobPause.Paused) ? "继续" : "暂停");
		if (PauseBtn.Text != text)
		{
			PauseBtn.Text = text;
		}
	}
	private void PauseBtn_Clicked(object sender, EventArgs e)
	{
		if (!_batchRunning)
		{
			return;
		}
		if (VideoJobQueue.IsPaused)
		{
			VideoJobQueue.Resume();
		}
		else
		{
			VideoJobQueue.Pause();
		}
		bool paused = VideoJobQueue.IsPaused;
		PauseBtn.Text = (paused ? "继续" : "暂停");
		AppDebug.LogAction(paused ? $"{JobKindName}页:暂停" : $"{JobKindName}页:继续");
		try
		{
			JobHost.Report(JobHost.Pct, paused ? "已暂停" : "继续");
		}
		catch
		{
		}
		Status.Text = paused ? "已暂停" : ((_lastMsg.Length > 0) ? _lastMsg : "处理中…");
	}

	private void CancelBtn_Clicked(object sender, EventArgs e)
	{
		// 批量已结束(或正在停)时不再弹确认框:防止结束后残留的那一次点击把遮罩重新翻出来。
		if (!_batchRunning || !CancelBtn.IsEnabled)
		{
			return;
		}
		AppDebug.LogAction($"{JobKindName}页:点了停止(等确认)");
		SpringMotion.ShowOverlaySpring(StopOverlay, FindDescendantBorder(StopOverlay));
	}

	private void StopOverlay_Tapped(object sender, TappedEventArgs e)
	{
		StopOverlay.IsVisible = false;
	}

	private void StopCancel_Clicked(object sender, EventArgs e)
	{
		AppDebug.LogAction($"{JobKindName}页:停止已取消");
		StopOverlay.IsVisible = false;
	}

	private void StopOk_Clicked(object sender, EventArgs e)
	{
		StopOverlay.IsVisible = false;
		if (_cancelRequested)
		{
			return;
		}
		_cancelRequested = true;
		AppDebug.LogAction($"{JobKindName}页:确认停止");
		_ = _batchSource?.CancelAsync();
		JobPause.Reset();
		// 取消只发一次:停按钮立刻转成「停止中…」并置灰,避免用户反复点、反复确认。
		CancelBtn.Text = "停止中…";
		CancelBtn.IsEnabled = false;
		PauseBtn.IsEnabled = false;
		Status.Text = "正在停止…";
	}

	private async void RemoveItem_Tapped(object sender, TappedEventArgs e)
	{
		object parameter = e.Parameter;
		if (!(parameter is VideoItem item))
		{
			return;
		}
		if (Busy.IsRunning || _starting)
		{
			await DisplayAlert("提示", "处理期间无法删除,请先停止任务", "确定");
			return;
		}
		if (_exporting)
		{
			await DisplayAlert("提示", "正在导出结果,请稍候再删除", "确定");
			return;
		}
		if (_picking)
		{
			await DisplayAlert("提示", "正在导入视频,请稍候再删除", "确定");
			return;
		}
		// 删除不再用 90ms 忽明忽暗的闪屏:列表自身保持稳定,靠行内缩略图/状态即时更新反馈。
		_items.Remove(item);
		try
		{
			if (File.Exists(item.Path))
			{
				File.Delete(item.Path);
			}
		}
		catch
		{
		}
		if (_items.Count == 0)
		{
			VideoList.IsVisible = false;
			VideoPlaceholder.IsVisible = true;
			RunBtn.IsEnabled = false;
			VideoInfoCard.IsVisible = false;
		}
		else
		{
			RefreshVideoInfo();
		}
		ApplyListCardHeight();
	}

	private void ApplyListCardHeight()
	{
		// 每行 56dp（42dp 缩略图 / 48dp 删除区 + 上下 4dp 内边距）+ 列表卡上下各 16dp 内边距 = 32 + 56n；
		// 矮屏按页面高度收紧上限，给下方参数/日志留出可滚动空间（视频运行时底栏还会再占两块）。
		double pageHeight = Height;
		double populatedCap = ((pageHeight > 0.0) ? Math.Clamp(pageHeight * 0.28, 148.0, 304.0) : 304.0);
		double emptyHeight = ((pageHeight > 0.0) ? Math.Clamp(pageHeight * 0.22, 116.0, 156.0) : 156.0);
		VideoListCard.IsVisible = _items.Count > 0;
		VideoListCard.HeightRequest = ((_items.Count == 0) ? emptyHeight : Math.Min(populatedCap, 32.0 + 56.0 * (double)_items.Count));
	}

	private void ShowResult(string title, string msg)
	{
		StopOverlay.IsVisible = false;
		ResultTitle.Text = title;
		ResultMsg.Text = msg;
		SpringMotion.ShowOverlaySpring(ResultOverlay, FindDescendantBorder(ResultOverlay));
	}

	private void ResultOkBtn_Clicked(object sender, EventArgs e)
	{
		ResultOverlay.IsVisible = false;
	}

	private void ResultOverlay_Tapped(object sender, TappedEventArgs e)
	{
		ResultOverlay.IsVisible = false;
	}

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	[MemberNotNull("PickVideoBtn")]
	[MemberNotNull("VideoListCard")]
	[MemberNotNull("VideoPlaceholder")]
	[MemberNotNull("VideoList")]
	[MemberNotNull("Busy")]
	[MemberNotNull("ParamScroll")]
	[MemberNotNull("VideoInfoCard")]
	[MemberNotNull("VideoInfoText")]
	[MemberNotNull("UpscaleCard")]
	[MemberNotNull("VScalePills")]
	[MemberNotNull("VModelPills")]
	[MemberNotNull("IVScalePills")]
	[MemberNotNull("VInterpEnginePick")]
	[MemberNotNull("VInterpCfgLabel")]
	[MemberNotNull("VInterpCfgPick")]
	[MemberNotNull("VInterpModelRow")]
	[MemberNotNull("VInterpModelPills")]
	[MemberNotNull("VSceneCutRow")]
	[MemberNotNull("VSceneCutCheck")]
	[MemberNotNull("VSceneCutSlider")]
	[MemberNotNull("DedupCard")]
	[MemberNotNull("DedupPills")]
	[MemberNotNull("DedupNeedInterp")]
	[MemberNotNull("DedupModeRow")]
	[MemberNotNull("DedupModePills")]
	[MemberNotNull("DedupSmartRow")]
	[MemberNotNull("DedupSmartPills")]
	[MemberNotNull("DedupAnimeRow")]
	[MemberNotNull("DedupAnimePills")]
	[MemberNotNull("DedupModeHint")]
	[MemberNotNull("DedupAlgoRow")]
	[MemberNotNull("DedupAlgoPills")]
	[MemberNotNull("DedupSampleRows")]
	[MemberNotNull("DedupFpsRow")]
	[MemberNotNull("DedupFpsPills")]
	[MemberNotNull("DedupFpsInputRow")]
	[MemberNotNull("DedupFpsEntry")]
	[MemberNotNull("DedupSsimRows")]
	[MemberNotNull("DedupSadSlider")]
	[MemberNotNull("DedupSsimSlider")]
	[MemberNotNull("VfrPills")]
	[MemberNotNull("VFmtPills")]
	[MemberNotNull("VAiMemPipeCheck")]
	[MemberNotNull("LogBox")]
	[MemberNotNull("LogScroll")]
	[MemberNotNull("LogLabel")]
	[MemberNotNull("RunBtn")]
	[MemberNotNull("LockHint")]
	[MemberNotNull("StatusBox")]
	[MemberNotNull("ProgBar")]
	[MemberNotNull("Status")]
	[MemberNotNull("RunCtlBar")]
	[MemberNotNull("PauseBtn")]
	[MemberNotNull("CancelBtn")]
	[MemberNotNull("StopOverlay")]
	[MemberNotNull("ResultOverlay")]
	[MemberNotNull("ResultTitle")]
	[MemberNotNull("ResultMsg")]
	[MemberNotNull("ResultOkBtn")]
	private void InitializeComponent()
	{
		StaticResourceExtension staticResourceExtension = new StaticResourceExtension();
		Setter setter = new Setter();
		Setter setter2 = new Setter();
		Setter setter3 = new Setter();
		Style style = new Style(typeof(Label));
		StaticResourceExtension staticResourceExtension2 = new StaticResourceExtension();
		Microsoft.Maui.Controls.Image image = new Microsoft.Maui.Controls.Image();
		Label label = new Label();
		HorizontalStackLayout horizontalStackLayout = new HorizontalStackLayout();
		StaticResourceExtension staticResourceExtension3 = new StaticResourceExtension();
		Button button = new Button();
		VerticalStackLayout verticalStackLayout = new VerticalStackLayout();
		StaticResourceExtension staticResourceExtension4 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension5 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension6 = new StaticResourceExtension();
		Label label2 = new Label();
		VerticalStackLayout verticalStackLayout2 = new VerticalStackLayout();
		DataTemplate dataTemplate = new DataTemplate();
		CollectionView collectionView = new CollectionView();
		StaticResourceExtension staticResourceExtension7 = new StaticResourceExtension();
		ActivityIndicator activityIndicator = new ActivityIndicator();
		Grid grid = new Grid();
		Border border = new Border();
		StaticResourceExtension staticResourceExtension8 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension9 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension10 = new StaticResourceExtension();
		Label label3 = new Label();
		StaticResourceExtension staticResourceExtension11 = new StaticResourceExtension();
		Label label4 = new Label();
		VerticalStackLayout verticalStackLayout3 = new VerticalStackLayout();
		Border border2 = new Border();
		StaticResourceExtension staticResourceExtension12 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension13 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension14 = new StaticResourceExtension();
		Label label5 = new Label();
		PillGroup pillGroup = new PillGroup();
		StaticResourceExtension staticResourceExtension15 = new StaticResourceExtension();
		Label label6 = new Label();
		PillGroup pillGroup2 = new PillGroup();
		VerticalStackLayout verticalStackLayout4 = new VerticalStackLayout();
		Border border3 = new Border();
		StaticResourceExtension staticResourceExtension16 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension17 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension18 = new StaticResourceExtension();
		Label label7 = new Label();
		PillGroup pillGroup3 = new PillGroup();
		StaticResourceExtension staticResourceExtension19 = new StaticResourceExtension();
		Label label8 = new Label();
		StaticResourceExtension staticResourceExtension20 = new StaticResourceExtension();
		Picker picker = new Picker();
		Grid grid2 = new Grid();
		StaticResourceExtension staticResourceExtension21 = new StaticResourceExtension();
		Label label9 = new Label();
		StaticResourceExtension staticResourceExtension22 = new StaticResourceExtension();
		Picker picker2 = new Picker();
		Grid grid3 = new Grid();
		StaticResourceExtension staticResourceExtension23 = new StaticResourceExtension();
		Label label10 = new Label();
		PillGroup pillGroup4 = new PillGroup();
		Grid grid4 = new Grid();
		StaticResourceExtension staticResourceExtension24 = new StaticResourceExtension();
		Label label11 = new Label();
		Switch sceneCutSwitch = new Switch();
		Grid grid5 = new Grid();
		SlideRow slideRow = new SlideRow();
		VerticalStackLayout verticalStackLayout5 = new VerticalStackLayout();
		Border border4 = new Border();
		StaticResourceExtension staticResourceExtension25 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension26 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension27 = new StaticResourceExtension();
		Label label12 = new Label();
		PillGroup pillGroup5 = new PillGroup();
		StaticResourceExtension staticResourceExtension28 = new StaticResourceExtension();
		Label label13 = new Label();
		StaticResourceExtension staticResourceExtension29 = new StaticResourceExtension();
		Label label14 = new Label();
		PillGroup pillGroup6 = new PillGroup();
		Grid grid6 = new Grid();
		StaticResourceExtension staticResourceExtension30 = new StaticResourceExtension();
		Label label15 = new Label();
		PillGroup pillGroup7 = new PillGroup();
		Grid grid7 = new Grid();
		StaticResourceExtension staticResourceExtension31 = new StaticResourceExtension();
		Label label16 = new Label();
		PillGroup pillGroup8 = new PillGroup();
		Grid grid8 = new Grid();
		StaticResourceExtension staticResourceExtension32 = new StaticResourceExtension();
		Label label17 = new Label();
		StaticResourceExtension staticResourceExtension33 = new StaticResourceExtension();
		Label label18 = new Label();
		PillGroup pillGroup9 = new PillGroup();
		Grid grid9 = new Grid();
		StaticResourceExtension staticResourceExtension34 = new StaticResourceExtension();
		Label label19 = new Label();
		PillGroup pillGroup10 = new PillGroup();
		Grid grid10 = new Grid();
		StaticResourceExtension staticResourceExtension35 = new StaticResourceExtension();
		Label label20 = new Label();
		StaticResourceExtension staticResourceExtension36 = new StaticResourceExtension();
		Entry entry = new Entry();
		Grid grid11 = new Grid();
		VerticalStackLayout verticalStackLayout6 = new VerticalStackLayout();
		SlideRow slideRow2 = new SlideRow();
		SlideRow slideRow3 = new SlideRow();
		VerticalStackLayout verticalStackLayout7 = new VerticalStackLayout();
		VerticalStackLayout verticalStackLayout8 = new VerticalStackLayout();
		Border border5 = new Border();
		StaticResourceExtension staticResourceExtension37 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension38 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension39 = new StaticResourceExtension();
		Label label21 = new Label();
		StaticResourceExtension staticResourceExtension40 = new StaticResourceExtension();
		Label label22 = new Label();
		PillGroup pillGroup11 = new PillGroup();
		Grid grid12 = new Grid();
		StaticResourceExtension staticResourceExtension41 = new StaticResourceExtension();
		Label label23 = new Label();
		PillGroup pillGroup12 = new PillGroup();
		Grid grid13 = new Grid();
		StaticResourceExtension staticResourceExtension42 = new StaticResourceExtension();
		Label label24 = new Label();
		Switch aiMemPipeSwitch = new Switch();
		Grid grid14 = new Grid();
		VerticalStackLayout verticalStackLayout9 = new VerticalStackLayout();
		Border border6 = new Border();
		StaticResourceExtension staticResourceExtension43 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension44 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension45 = new StaticResourceExtension();
		Label label25 = new Label();
		ScrollView scrollView = new ScrollView();
		Border border7 = new Border();
		BoxView boxView = new BoxView();
		VerticalStackLayout verticalStackLayout10 = new VerticalStackLayout();
		ScrollView scrollView2 = new ScrollView();
		StaticResourceExtension staticResourceExtension46 = new StaticResourceExtension();
		Button button2 = new Button();
		StaticResourceExtension staticResourceExtension47 = new StaticResourceExtension();
		Label label26 = new Label();
		VerticalStackLayout verticalStackLayout11 = new VerticalStackLayout();
		StaticResourceExtension staticResourceExtension48 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension49 = new StaticResourceExtension();
		ProgressBar progressBar = new ProgressBar();
		StaticResourceExtension staticResourceExtension50 = new StaticResourceExtension();
		Label label27 = new Label();
		VerticalStackLayout verticalStackLayout12 = new VerticalStackLayout();
		StaticResourceExtension staticResourceExtension51 = new StaticResourceExtension();
		Button button3 = new Button();
		StaticResourceExtension staticResourceExtension52 = new StaticResourceExtension();
		Button button4 = new Button();
		Grid grid15 = new Grid();
		StaticResourceExtension staticResourceExtension53 = new StaticResourceExtension();
		TapGestureRecognizer tapGestureRecognizer2 = new TapGestureRecognizer();
		StaticResourceExtension staticResourceExtension54 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension55 = new StaticResourceExtension();
		Label label28 = new Label();
		StaticResourceExtension staticResourceExtension56 = new StaticResourceExtension();
		Label label29 = new Label();
		StaticResourceExtension staticResourceExtension57 = new StaticResourceExtension();
		Button button5 = new Button();
		StaticResourceExtension staticResourceExtension58 = new StaticResourceExtension();
		Button button6 = new Button();
		Grid grid16 = new Grid();
		VerticalStackLayout verticalStackLayout13 = new VerticalStackLayout();
		Border border8 = new Border();
		Grid grid17 = new Grid();
		StaticResourceExtension staticResourceExtension59 = new StaticResourceExtension();
		TapGestureRecognizer tapGestureRecognizer3 = new TapGestureRecognizer();
		StaticResourceExtension staticResourceExtension60 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension61 = new StaticResourceExtension();
		Label label30 = new Label();
		StaticResourceExtension staticResourceExtension62 = new StaticResourceExtension();
		Label label31 = new Label();
		StaticResourceExtension staticResourceExtension63 = new StaticResourceExtension();
		Button button7 = new Button();
		VerticalStackLayout verticalStackLayout14 = new VerticalStackLayout();
		Border border9 = new Border();
		Grid grid18 = new Grid();
		Grid grid19 = new Grid();
		VideoJobPageBase videoPage;
		NameScope nameScope = (NameScope)(NameScope.GetNameScope(videoPage = this) ?? new NameScope());
		NameScope.SetNameScope(videoPage, nameScope);
		NameScope nameScope2 = new NameScope();
		NameScope nameScope3 = new NameScope();
		NameScope nameScope4 = new NameScope();
		grid19.transientNamescope = nameScope;
		verticalStackLayout.transientNamescope = nameScope;
		horizontalStackLayout.transientNamescope = nameScope;
		image.transientNamescope = nameScope;
		label.transientNamescope = nameScope;
		button.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("PickVideoBtn", (object)button);
		if (button.StyleId == null)
		{
			button.StyleId = "PickVideoBtn";
		}
		border.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VideoListCard", (object)border);
		if (border.StyleId == null)
		{
			border.StyleId = "VideoListCard";
		}
		grid.transientNamescope = nameScope;
		verticalStackLayout2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VideoPlaceholder", (object)verticalStackLayout2);
		if (verticalStackLayout2.StyleId == null)
		{
			verticalStackLayout2.StyleId = "VideoPlaceholder";
		}
		label2.transientNamescope = nameScope;
		collectionView.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VideoList", (object)collectionView);
		if (collectionView.StyleId == null)
		{
			collectionView.StyleId = "VideoList";
		}
		activityIndicator.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("Busy", (object)activityIndicator);
		if (activityIndicator.StyleId == null)
		{
			activityIndicator.StyleId = "Busy";
		}
		scrollView2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ParamScroll", (object)scrollView2);
		if (scrollView2.StyleId == null)
		{
			scrollView2.StyleId = "ParamScroll";
		}
		verticalStackLayout10.transientNamescope = nameScope;
		border2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VideoInfoCard", (object)border2);
		if (border2.StyleId == null)
		{
			border2.StyleId = "VideoInfoCard";
		}
		verticalStackLayout3.transientNamescope = nameScope;
		label3.transientNamescope = nameScope;
		label4.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VideoInfoText", (object)label4);
		if (label4.StyleId == null)
		{
			label4.StyleId = "VideoInfoText";
		}
		border3.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("UpscaleCard", (object)border3);
		if (border3.StyleId == null)
		{
			border3.StyleId = "UpscaleCard";
		}
		verticalStackLayout4.transientNamescope = nameScope;
		label5.transientNamescope = nameScope;
		pillGroup.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VScalePills", (object)pillGroup);
		if (pillGroup.StyleId == null)
		{
			pillGroup.StyleId = "VScalePills";
		}
		label6.transientNamescope = nameScope;
		pillGroup2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VModelPills", (object)pillGroup2);
		if (pillGroup2.StyleId == null)
		{
			pillGroup2.StyleId = "VModelPills";
		}
		border4.transientNamescope = nameScope;
		verticalStackLayout5.transientNamescope = nameScope;
		label7.transientNamescope = nameScope;
		pillGroup3.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("IVScalePills", (object)pillGroup3);
		if (pillGroup3.StyleId == null)
		{
			pillGroup3.StyleId = "IVScalePills";
		}
		grid2.transientNamescope = nameScope;
		label8.transientNamescope = nameScope;
		picker.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VInterpEnginePick", (object)picker);
		if (picker.StyleId == null)
		{
			picker.StyleId = "VInterpEnginePick";
		}
		grid3.transientNamescope = nameScope;
		label9.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VInterpCfgLabel", (object)label9);
		if (label9.StyleId == null)
		{
			label9.StyleId = "VInterpCfgLabel";
		}
		picker2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VInterpCfgPick", (object)picker2);
		if (picker2.StyleId == null)
		{
			picker2.StyleId = "VInterpCfgPick";
		}
		grid4.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VInterpModelRow", (object)grid4);
		if (grid4.StyleId == null)
		{
			grid4.StyleId = "VInterpModelRow";
		}
		label10.transientNamescope = nameScope;
		pillGroup4.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VInterpModelPills", (object)pillGroup4);
		if (pillGroup4.StyleId == null)
		{
			pillGroup4.StyleId = "VInterpModelPills";
		}
		grid5.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VSceneCutRow", (object)grid5);
		if (grid5.StyleId == null)
		{
			grid5.StyleId = "VSceneCutRow";
		}
		label11.transientNamescope = nameScope;
		sceneCutSwitch.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VSceneCutCheck", (object)sceneCutSwitch);
		if (sceneCutSwitch.StyleId == null)
		{
			sceneCutSwitch.StyleId = "VSceneCutCheck";
		}
		slideRow.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VSceneCutSlider", (object)slideRow);
		if (slideRow.StyleId == null)
		{
			slideRow.StyleId = "VSceneCutSlider";
		}
		border5.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupCard", (object)border5);
		if (border5.StyleId == null)
		{
			border5.StyleId = "DedupCard";
		}
		verticalStackLayout8.transientNamescope = nameScope;
		label12.transientNamescope = nameScope;
		pillGroup5.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupPills", (object)pillGroup5);
		if (pillGroup5.StyleId == null)
		{
			pillGroup5.StyleId = "DedupPills";
		}
		label13.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupNeedInterp", (object)label13);
		if (label13.StyleId == null)
		{
			label13.StyleId = "DedupNeedInterp";
		}
		grid6.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupModeRow", (object)grid6);
		if (grid6.StyleId == null)
		{
			grid6.StyleId = "DedupModeRow";
		}
		label14.transientNamescope = nameScope;
		pillGroup6.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupModePills", (object)pillGroup6);
		if (pillGroup6.StyleId == null)
		{
			pillGroup6.StyleId = "DedupModePills";
		}
		grid7.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupSmartRow", (object)grid7);
		if (grid7.StyleId == null)
		{
			grid7.StyleId = "DedupSmartRow";
		}
		label15.transientNamescope = nameScope;
		pillGroup7.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupSmartPills", (object)pillGroup7);
		if (pillGroup7.StyleId == null)
		{
			pillGroup7.StyleId = "DedupSmartPills";
		}
		grid8.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupAnimeRow", (object)grid8);
		if (grid8.StyleId == null)
		{
			grid8.StyleId = "DedupAnimeRow";
		}
		label16.transientNamescope = nameScope;
		pillGroup8.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupAnimePills", (object)pillGroup8);
		if (pillGroup8.StyleId == null)
		{
			pillGroup8.StyleId = "DedupAnimePills";
		}
		label17.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupModeHint", (object)label17);
		if (label17.StyleId == null)
		{
			label17.StyleId = "DedupModeHint";
		}
		grid9.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupAlgoRow", (object)grid9);
		if (grid9.StyleId == null)
		{
			grid9.StyleId = "DedupAlgoRow";
		}
		label18.transientNamescope = nameScope;
		pillGroup9.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupAlgoPills", (object)pillGroup9);
		if (pillGroup9.StyleId == null)
		{
			pillGroup9.StyleId = "DedupAlgoPills";
		}
		verticalStackLayout6.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupSampleRows", (object)verticalStackLayout6);
		if (verticalStackLayout6.StyleId == null)
		{
			verticalStackLayout6.StyleId = "DedupSampleRows";
		}
		grid10.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupFpsRow", (object)grid10);
		if (grid10.StyleId == null)
		{
			grid10.StyleId = "DedupFpsRow";
		}
		label19.transientNamescope = nameScope;
		pillGroup10.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupFpsPills", (object)pillGroup10);
		if (pillGroup10.StyleId == null)
		{
			pillGroup10.StyleId = "DedupFpsPills";
		}
		grid11.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupFpsInputRow", (object)grid11);
		if (grid11.StyleId == null)
		{
			grid11.StyleId = "DedupFpsInputRow";
		}
		label20.transientNamescope = nameScope;
		entry.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupFpsEntry", (object)entry);
		if (entry.StyleId == null)
		{
			entry.StyleId = "DedupFpsEntry";
		}
		verticalStackLayout7.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupSsimRows", (object)verticalStackLayout7);
		if (verticalStackLayout7.StyleId == null)
		{
			verticalStackLayout7.StyleId = "DedupSsimRows";
		}
		slideRow2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupSadSlider", (object)slideRow2);
		if (slideRow2.StyleId == null)
		{
			slideRow2.StyleId = "DedupSadSlider";
		}
		slideRow3.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DedupSsimSlider", (object)slideRow3);
		if (slideRow3.StyleId == null)
		{
			slideRow3.StyleId = "DedupSsimSlider";
		}
		border6.transientNamescope = nameScope;
		verticalStackLayout9.transientNamescope = nameScope;
		label21.transientNamescope = nameScope;
		grid12.transientNamescope = nameScope;
		label22.transientNamescope = nameScope;
		pillGroup11.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VfrPills", (object)pillGroup11);
		if (pillGroup11.StyleId == null)
		{
			pillGroup11.StyleId = "VfrPills";
		}
		grid13.transientNamescope = nameScope;
		label23.transientNamescope = nameScope;
		pillGroup12.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VFmtPills", (object)pillGroup12);
		if (pillGroup12.StyleId == null)
		{
			pillGroup12.StyleId = "VFmtPills";
		}
		grid14.transientNamescope = nameScope;
		label24.transientNamescope = nameScope;
		aiMemPipeSwitch.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("VAiMemPipeCheck", (object)aiMemPipeSwitch);
		if (aiMemPipeSwitch.StyleId == null)
		{
			aiMemPipeSwitch.StyleId = "VAiMemPipeCheck";
		}
		border7.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LogBox", (object)border7);
		if (border7.StyleId == null)
		{
			border7.StyleId = "LogBox";
		}
		scrollView.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LogScroll", (object)scrollView);
		if (scrollView.StyleId == null)
		{
			scrollView.StyleId = "LogScroll";
		}
		label25.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LogLabel", (object)label25);
		if (label25.StyleId == null)
		{
			label25.StyleId = "LogLabel";
		}
		boxView.transientNamescope = nameScope;
		verticalStackLayout11.transientNamescope = nameScope;
		button2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("RunBtn", (object)button2);
		if (button2.StyleId == null)
		{
			button2.StyleId = "RunBtn";
		}
		label26.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LockHint", (object)label26);
		if (label26.StyleId == null)
		{
			label26.StyleId = "LockHint";
		}
		verticalStackLayout12.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("StatusBox", (object)verticalStackLayout12);
		if (verticalStackLayout12.StyleId == null)
		{
			verticalStackLayout12.StyleId = "StatusBox";
		}
		progressBar.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ProgBar", (object)progressBar);
		if (progressBar.StyleId == null)
		{
			progressBar.StyleId = "ProgBar";
		}
		label27.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("Status", (object)label27);
		if (label27.StyleId == null)
		{
			label27.StyleId = "Status";
		}
		grid15.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("RunCtlBar", (object)grid15);
		if (grid15.StyleId == null)
		{
			grid15.StyleId = "RunCtlBar";
		}
		button3.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("PauseBtn", (object)button3);
		if (button3.StyleId == null)
		{
			button3.StyleId = "PauseBtn";
		}
		button4.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("CancelBtn", (object)button4);
		if (button4.StyleId == null)
		{
			button4.StyleId = "CancelBtn";
		}
		grid17.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("StopOverlay", (object)grid17);
		if (grid17.StyleId == null)
		{
			grid17.StyleId = "StopOverlay";
		}
		tapGestureRecognizer2.transientNamescope = nameScope;
		border8.transientNamescope = nameScope;
		verticalStackLayout13.transientNamescope = nameScope;
		label28.transientNamescope = nameScope;
		label29.transientNamescope = nameScope;
		grid16.transientNamescope = nameScope;
		button5.transientNamescope = nameScope;
		button6.transientNamescope = nameScope;
		grid18.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultOverlay", (object)grid18);
		if (grid18.StyleId == null)
		{
			grid18.StyleId = "ResultOverlay";
		}
		tapGestureRecognizer3.transientNamescope = nameScope;
		border9.transientNamescope = nameScope;
		verticalStackLayout14.transientNamescope = nameScope;
		label30.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultTitle", (object)label30);
		if (label30.StyleId == null)
		{
			label30.StyleId = "ResultTitle";
		}
		label31.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultMsg", (object)label31);
		if (label31.StyleId == null)
		{
			label31.StyleId = "ResultMsg";
		}
		button7.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultOkBtn", (object)button7);
		if (button7.StyleId == null)
		{
			button7.StyleId = "ResultOkBtn";
		}
		PickVideoBtn = button;
		VideoListCard = border;
		VideoPlaceholder = verticalStackLayout2;
		VideoList = collectionView;
		Busy = activityIndicator;
		ParamScroll = scrollView2;
		VideoInfoCard = border2;
		VideoInfoText = label4;
		UpscaleCard = border3;
		VScalePills = pillGroup;
		VModelPills = pillGroup2;
		IVScalePills = pillGroup3;
		VInterpEnginePick = picker;
		VInterpCfgLabel = label9;
		VInterpCfgPick = picker2;
		VInterpModelRow = grid4;
		VInterpModelPills = pillGroup4;
		VSceneCutRow = grid5;
		VSceneCutCheck = sceneCutSwitch;
		VSceneCutSlider = slideRow;
		DedupCard = border5;
		DedupPills = pillGroup5;
		DedupNeedInterp = label13;
		DedupModeRow = grid6;
		DedupModePills = pillGroup6;
		DedupSmartRow = grid7;
		DedupSmartPills = pillGroup7;
		DedupAnimeRow = grid8;
		DedupAnimePills = pillGroup8;
		DedupModeHint = label17;
		DedupAlgoRow = grid9;
		DedupAlgoPills = pillGroup9;
		DedupSampleRows = verticalStackLayout6;
		DedupFpsRow = grid10;
		DedupFpsPills = pillGroup10;
		DedupFpsInputRow = grid11;
		DedupFpsEntry = entry;
		DedupSsimRows = verticalStackLayout7;
		DedupSadSlider = slideRow2;
		DedupSsimSlider = slideRow3;
		VfrPills = pillGroup11;
		VFmtPills = pillGroup12;
		VAiMemPipeCheck = aiMemPipeSwitch;
		LogBox = border7;
		LogScroll = scrollView;
		LogLabel = label25;
		RunBtn = button2;
		LockHint = label26;
		StatusBox = verticalStackLayout12;
		ProgBar = progressBar;
		Status = label27;
		RunCtlBar = grid15;
		PauseBtn = button3;
		CancelBtn = button4;
		StopOverlay = grid17;
		ResultOverlay = grid18;
		ResultTitle = label30;
		ResultMsg = label31;
		ResultOkBtn = button7;
		videoPage.SetValue(Page.TitleProperty, IsInterpPage ? "视频补帧" : "视频超分");
		staticResourceExtension.Key = "AppBg";
		XamlServiceProvider xamlServiceProvider = new XamlServiceProvider();
		Type? typeFromHandle = typeof(IProvideValueTarget);
		object[] array = new object[0 + 1];
		array[0] = videoPage;
		object service;
		xamlServiceProvider.Add(typeFromHandle, service = new SimpleValueTargetProvider(array, VisualElement.BackgroundColorProperty, new NameScope[2] { nameScope, nameScope }, notused: false));
		xamlServiceProvider.Add(typeof(IReferenceProvider), service);
		Type? typeFromHandle2 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver = new XmlNamespaceResolver();
		xmlNamespaceResolver.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider.Add(typeFromHandle2, new XamlTypeResolver(xmlNamespaceResolver, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(7, 14)));
		object obj = ((IMarkupExtension)staticResourceExtension).ProvideValue((IServiceProvider)xamlServiceProvider);
		videoPage.SetValue(VisualElement.BackgroundColorProperty, (obj == null || !typeof(BindingBase).IsAssignableFrom(obj.GetType())) ? obj : obj);
		videoPage.SetValue(Shell.NavBarIsVisibleProperty, false);
		setter.Property = Label.TextColorProperty;
		setter.Value = "TextSecondary";
		setter.Value = DesignV2.TextSecondary;
		style.Setters.Add(setter);
		setter2.Property = Label.FontSizeProperty;
		setter2.Value = "13";
		setter2.Value = 13.0;
		style.Setters.Add(setter2);
		setter3.Property = View.VerticalOptionsProperty;
		setter3.Value = "Center";
		setter3.Value = LayoutOptions.Center;
		style.Setters.Add(setter3);
		videoPage.Resources.Add("OptLabel", style);
		grid19.SetValue(Grid.RowDefinitionsProperty, new RowDefinitionCollection(new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)));
		grid19.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(16.0, 10.0, 16.0, 0.0));
		grid19.SetValue(Grid.RowSpacingProperty, 10.0);
		staticResourceExtension2.Key = "AppBg";
		XamlServiceProvider xamlServiceProvider2 = new XamlServiceProvider();
		Type? typeFromHandle3 = typeof(IProvideValueTarget);
		object[] array2 = new object[0 + 2];
		array2[0] = grid19;
		array2[1] = videoPage;
		object service2;
		xamlServiceProvider2.Add(typeFromHandle3, service2 = new SimpleValueTargetProvider(array2, VisualElement.BackgroundColorProperty, new NameScope[3] { nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider2.Add(typeof(IReferenceProvider), service2);
		Type? typeFromHandle4 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver2 = new XmlNamespaceResolver();
		xmlNamespaceResolver2.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver2.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver2.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider2.Add(typeFromHandle4, new XamlTypeResolver(xmlNamespaceResolver2, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider2.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(18, 11)));
		object obj2 = ((IMarkupExtension)staticResourceExtension2).ProvideValue((IServiceProvider)xamlServiceProvider2);
		grid19.SetValue(VisualElement.BackgroundColorProperty, (obj2 == null || !typeof(BindingBase).IsAssignableFrom(obj2.GetType())) ? obj2 : obj2);
		verticalStackLayout.SetValue(Grid.RowProperty, 0);
		verticalStackLayout.SetValue(StackBase.SpacingProperty, 10.0);
		// 视频补帧/超分共用统一品牌页头：仅 AP 徽标 + ALH Pro（点按打开官网），不再显示页面名/说明副标题。
		BrandHeader.Configure(horizontalStackLayout, image, label, videoPage);
		verticalStackLayout.Children.Add(horizontalStackLayout);
		button.SetValue(Button.TextProperty, "选择视频");
		staticResourceExtension3.Key = "CardBtn";
		XamlServiceProvider xamlServiceProvider3 = new XamlServiceProvider();
		Type? typeFromHandle5 = typeof(IProvideValueTarget);
		object[] array3 = new object[0 + 4];
		array3[0] = button;
		array3[1] = verticalStackLayout;
		array3[2] = grid19;
		array3[3] = videoPage;
		object service3;
		xamlServiceProvider3.Add(typeFromHandle5, service3 = new SimpleValueTargetProvider(array3, VisualElement.StyleProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider3.Add(typeof(IReferenceProvider), service3);
		Type? typeFromHandle6 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver3 = new XmlNamespaceResolver();
		xmlNamespaceResolver3.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver3.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver3.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider3.Add(typeFromHandle6, new XamlTypeResolver(xmlNamespaceResolver3, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider3.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(31, 60)));
		object obj3 = ((IMarkupExtension)staticResourceExtension3).ProvideValue((IServiceProvider)xamlServiceProvider3);
		button.SetValue(VisualElement.StyleProperty, (obj3 == null || !typeof(BindingBase).IsAssignableFrom(obj3.GetType())) ? obj3 : obj3);
		button.Clicked += videoPage.PickVideoBtn_Clicked;
		verticalStackLayout.Children.Add(button);
		grid19.Children.Add(verticalStackLayout);
		border.SetValue(Grid.RowProperty, 1);
		border.SetValue(VisualElement.HeightRequestProperty, 156.0);
		staticResourceExtension4.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider4 = new XamlServiceProvider();
		Type? typeFromHandle7 = typeof(IProvideValueTarget);
		object[] array4 = new object[0 + 3];
		array4[0] = border;
		array4[1] = grid19;
		array4[2] = videoPage;
		object service4;
		xamlServiceProvider4.Add(typeFromHandle7, service4 = new SimpleValueTargetProvider(array4, Border.StrokeProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider4.Add(typeof(IReferenceProvider), service4);
		Type? typeFromHandle8 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver4 = new XmlNamespaceResolver();
		xmlNamespaceResolver4.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver4.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver4.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider4.Add(typeFromHandle8, new XamlTypeResolver(xmlNamespaceResolver4, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider4.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(38, 17)));
		object obj4 = ((IMarkupExtension)staticResourceExtension4).ProvideValue((IServiceProvider)xamlServiceProvider4);
		border.SetValue(Border.StrokeProperty, (obj4 == null || !typeof(BindingBase).IsAssignableFrom(obj4.GetType())) ? obj4 : obj4);
		staticResourceExtension5.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider5 = new XamlServiceProvider();
		Type? typeFromHandle9 = typeof(IProvideValueTarget);
		object[] array5 = new object[0 + 3];
		array5[0] = border;
		array5[1] = grid19;
		array5[2] = videoPage;
		object service5;
		xamlServiceProvider5.Add(typeFromHandle9, service5 = new SimpleValueTargetProvider(array5, VisualElement.BackgroundColorProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider5.Add(typeof(IReferenceProvider), service5);
		Type? typeFromHandle10 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver5 = new XmlNamespaceResolver();
		xmlNamespaceResolver5.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver5.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver5.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider5.Add(typeFromHandle10, new XamlTypeResolver(xmlNamespaceResolver5, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider5.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(38, 54)));
		object obj5 = ((IMarkupExtension)staticResourceExtension5).ProvideValue((IServiceProvider)xamlServiceProvider5);
		border.SetValue(VisualElement.BackgroundColorProperty, (obj5 == null || !typeof(BindingBase).IsAssignableFrom(obj5.GetType())) ? obj5 : obj5);
		border.SetValue(Border.StrokeThicknessProperty, 1.0);
		border.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		verticalStackLayout2.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		verticalStackLayout2.SetValue(StackBase.SpacingProperty, 8.0);
		label2.SetValue(Label.TextProperty, IsInterpPage ? "选择视频（可多选）\n补帧 / 去除重复帧 / 转场" : "选择视频（可多选）\n超分 2 / 3 / 4 倍");
		label2.SetValue(Label.FontSizeProperty, 15.0);
		label2.SetValue(Label.HorizontalTextAlignmentProperty, TextAlignment.Center);
		staticResourceExtension6.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider6 = new XamlServiceProvider();
		Type? typeFromHandle11 = typeof(IProvideValueTarget);
		object[] array6 = new object[0 + 6];
		array6[0] = label2;
		array6[1] = verticalStackLayout2;
		array6[2] = grid;
		array6[3] = border;
		array6[4] = grid19;
		array6[5] = videoPage;
		object service6;
		xamlServiceProvider6.Add(typeFromHandle11, service6 = new SimpleValueTargetProvider(array6, Label.TextColorProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider6.Add(typeof(IReferenceProvider), service6);
		Type? typeFromHandle12 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver6 = new XmlNamespaceResolver();
		xmlNamespaceResolver6.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver6.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver6.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider6.Add(typeFromHandle12, new XamlTypeResolver(xmlNamespaceResolver6, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider6.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(44, 61)));
		object obj6 = ((IMarkupExtension)staticResourceExtension6).ProvideValue((IServiceProvider)xamlServiceProvider6);
		label2.SetValue(Label.TextColorProperty, (obj6 == null || !typeof(BindingBase).IsAssignableFrom(obj6.GetType())) ? obj6 : obj6);
		verticalStackLayout2.Children.Add(label2);
		grid.Children.Add(verticalStackLayout2);
		collectionView.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		collectionView.SetValue(View.MarginProperty, new Thickness(8.0));
		NameScope _scope0 = nameScope;
		NameScope _scope1 = nameScope;
		NameScope _scope2 = nameScope;
		NameScope _scope3 = nameScope;
		NameScope _scope4 = nameScope;
		NameScope _scope5 = nameScope;
		NameScope _scope6 = nameScope;
		NameScope _scope7 = nameScope;
		NameScope _scope8 = nameScope2;
		NameScope _scope9 = nameScope2;
		NameScope _scope10 = nameScope2;
		NameScope _scope11 = nameScope3;
		NameScope _scope12 = nameScope3;
		NameScope _scope13 = nameScope3;
		NameScope _scope14 = nameScope4;
		NameScope _scope15 = nameScope4;
		NameScope _scope16 = nameScope4;
		NameScope _scope17 = nameScope;
		NameScope _scope18 = nameScope;
		NameScope _scope19 = nameScope;
		NameScope _scope20 = nameScope;
		NameScope _scope21 = nameScope;
		NameScope _scope22 = nameScope;
		NameScope _scope23 = nameScope;
		NameScope _scope24 = nameScope;
		NameScope _scope25 = nameScope;
		NameScope _scope26 = nameScope;
		NameScope _scope27 = nameScope;
		NameScope _scope28 = nameScope;
		NameScope _scope29 = nameScope;
		NameScope _scope30 = nameScope;
		NameScope _scope31 = nameScope;
		NameScope _scope32 = nameScope;
		NameScope _scope33 = nameScope;
		NameScope _scope34 = nameScope;
		NameScope _scope35 = nameScope;
		NameScope _scope36 = nameScope;
		NameScope _scope37 = nameScope;
		NameScope _scope38 = nameScope;
		NameScope _scope39 = nameScope;
		NameScope _scope40 = nameScope;
		NameScope _scope41 = nameScope;
		NameScope _scope42 = nameScope;
		NameScope _scope43 = nameScope;
		NameScope _scope44 = nameScope;
		NameScope _scope45 = nameScope;
		NameScope _scope46 = nameScope;
		NameScope _scope47 = nameScope;
		NameScope _scope48 = nameScope;
		NameScope _scope49 = nameScope;
		NameScope _scope50 = nameScope;
		NameScope _scope51 = nameScope;
		NameScope _scope52 = nameScope;
		NameScope _scope53 = nameScope;
		NameScope _scope54 = nameScope;
		NameScope _scope55 = nameScope;
		NameScope _scope56 = nameScope;
		NameScope _scope57 = nameScope;
		NameScope _scope58 = nameScope;
		NameScope _scope59 = nameScope;
		NameScope _scope60 = nameScope;
		NameScope _scope61 = nameScope;
		NameScope _scope62 = nameScope;
		NameScope _scope63 = nameScope;
		NameScope _scope64 = nameScope;
		NameScope _scope65 = nameScope;
		NameScope _scope66 = nameScope;
		NameScope _scope67 = nameScope;
		NameScope _scope68 = nameScope;
		NameScope _scope69 = nameScope;
		NameScope _scope70 = nameScope;
		NameScope _scope71 = nameScope;
		NameScope _scope72 = nameScope;
		NameScope _scope73 = nameScope;
		NameScope _scope74 = nameScope;
		NameScope _scope75 = nameScope;
		NameScope _scope76 = nameScope;
		NameScope _scope77 = nameScope;
		NameScope _scope78 = nameScope;
		NameScope _scope79 = nameScope;
		NameScope _scope80 = nameScope;
		NameScope _scope81 = nameScope;
		NameScope _scope82 = nameScope;
		NameScope _scope83 = nameScope;
		NameScope _scope84 = nameScope;
		NameScope _scope85 = nameScope;
		NameScope _scope86 = nameScope;
		NameScope _scope87 = nameScope;
		NameScope _scope88 = nameScope;
		NameScope _scope89 = nameScope;
		NameScope _scope90 = nameScope;
		NameScope _scope91 = nameScope;
		NameScope _scope92 = nameScope;
		NameScope _scope93 = nameScope;
		NameScope _scope94 = nameScope;
		NameScope _scope95 = nameScope;
		NameScope _scope96 = nameScope;
		NameScope _scope97 = nameScope;
		NameScope _scope98 = nameScope;
		NameScope _scope99 = nameScope;
		NameScope _scope100 = nameScope;
		NameScope _scope101 = nameScope;
		NameScope _scope102 = nameScope;
		NameScope _scope103 = nameScope;
		NameScope _scope104 = nameScope;
		NameScope _scope105 = nameScope;
		NameScope _scope106 = nameScope;
		NameScope _scope107 = nameScope;
		NameScope _scope108 = nameScope;
		NameScope _scope109 = nameScope;
		NameScope _scope110 = nameScope;
		NameScope _scope111 = nameScope;
		NameScope _scope112 = nameScope;
		NameScope _scope113 = nameScope;
		NameScope _scope114 = nameScope;
		NameScope _scope115 = nameScope;
		NameScope _scope116 = nameScope;
		NameScope _scope117 = nameScope;
		NameScope _scope118 = nameScope;
		NameScope _scope119 = nameScope;
		NameScope _scope120 = nameScope;
		NameScope _scope121 = nameScope;
		NameScope _scope122 = nameScope;
		NameScope _scope123 = nameScope;
		NameScope _scope124 = nameScope;
		NameScope _scope125 = nameScope;
		NameScope _scope126 = nameScope;
		NameScope _scope127 = nameScope;
		NameScope _scope128 = nameScope;
		NameScope _scope129 = nameScope;
		NameScope _scope130 = nameScope;
		NameScope _scope131 = nameScope;
		NameScope _scope132 = nameScope;
		NameScope _scope133 = nameScope;
		NameScope _scope134 = nameScope;
		NameScope _scope135 = nameScope;
		NameScope _scope136 = nameScope;
		NameScope _scope137 = nameScope;
		NameScope _scope138 = nameScope;
		NameScope _scope139 = nameScope;
		NameScope _scope140 = nameScope;
		NameScope _scope141 = nameScope;
		NameScope _scope142 = nameScope;
		NameScope _scope143 = nameScope;
		NameScope _scope144 = nameScope;
		NameScope _scope145 = nameScope;
		NameScope _scope146 = nameScope;
		NameScope _scope147 = nameScope;
		NameScope _scope148 = nameScope;
		NameScope _scope149 = nameScope;
		NameScope _scope150 = nameScope;
		NameScope _scope151 = nameScope;
		NameScope _scope152 = nameScope;
		NameScope _scope153 = nameScope;
		NameScope _scope154 = nameScope;
		NameScope _scope155 = nameScope;
		NameScope _scope156 = nameScope;
		NameScope _scope157 = nameScope;
		NameScope _scope158 = nameScope;
		NameScope _scope159 = nameScope;
		NameScope _scope160 = nameScope;
		NameScope _scope161 = nameScope;
		NameScope _scope162 = nameScope;
		NameScope _scope163 = nameScope;
		NameScope _scope164 = nameScope;
		NameScope _scope165 = nameScope;
		NameScope _scope166 = nameScope;
		NameScope _scope167 = nameScope;
		NameScope _scope168 = nameScope;
		NameScope _scope169 = nameScope;
		NameScope _scope170 = nameScope;
		NameScope _scope171 = nameScope;
		NameScope _scope172 = nameScope;
		NameScope _scope173 = nameScope;
		NameScope _scope174 = nameScope;
		NameScope _scope175 = nameScope;
		NameScope _scope176 = nameScope;
		NameScope _scope177 = nameScope;
		NameScope _scope178 = nameScope;
		NameScope _scope179 = nameScope;
		NameScope _scope180 = nameScope;
		NameScope _scope181 = nameScope;
		NameScope _scope182 = nameScope;
		NameScope _scope183 = nameScope;
		NameScope _scope184 = nameScope;
		NameScope _scope185 = nameScope;
		NameScope _scope186 = nameScope;
		NameScope _scope187 = nameScope;
		NameScope _scope188 = nameScope;
		NameScope _scope189 = nameScope;
		NameScope _scope190 = nameScope;
		NameScope _scope191 = nameScope;
		NameScope _scope192 = nameScope;
		NameScope _scope193 = nameScope;
		NameScope _scope194 = nameScope;
		NameScope _scope195 = nameScope;
		NameScope _scope196 = nameScope;
		NameScope _scope197 = nameScope;
		NameScope _scope198 = nameScope;
		NameScope _scope199 = nameScope;
		NameScope _scope200 = nameScope;
		NameScope _scope201 = nameScope;
		NameScope _scope202 = nameScope;
		NameScope _scope203 = nameScope;
		NameScope _scope204 = nameScope;
		NameScope _scope205 = nameScope;
		NameScope _scope206 = nameScope;
		NameScope _scope207 = nameScope;
		NameScope _scope208 = nameScope;
		NameScope _scope209 = nameScope;
		NameScope _scope210 = nameScope;
		NameScope _scope211 = nameScope;
		NameScope _scope212 = nameScope;
		NameScope _scope213 = nameScope;
		NameScope _scope214 = nameScope;
		NameScope _scope215 = nameScope;
		NameScope _scope216 = nameScope;
		NameScope _scope217 = nameScope;
		NameScope _scope218 = nameScope;
		NameScope _scope219 = nameScope;
		NameScope _scope220 = nameScope;
		NameScope _scope221 = nameScope;
		NameScope _scope222 = nameScope;
		NameScope _scope223 = nameScope;
		NameScope _scope224 = nameScope;
		NameScope _scope225 = nameScope;
		NameScope _scope226 = nameScope;
		NameScope _scope227 = nameScope;
		NameScope _scope228 = nameScope;
		NameScope _scope229 = nameScope;
		NameScope _scope230 = nameScope;
		NameScope _scope231 = nameScope;
		NameScope _scope232 = nameScope;
		NameScope _scope233 = nameScope;
		NameScope _scope234 = nameScope;
		NameScope _scope235 = nameScope;
		NameScope _scope236 = nameScope;
		NameScope _scope237 = nameScope;
		NameScope _scope238 = nameScope;
		NameScope _scope239 = nameScope;
		NameScope _scope240 = nameScope;
		NameScope _scope241 = nameScope;
		NameScope _scope242 = nameScope;
		NameScope _scope243 = nameScope;
		NameScope _scope244 = nameScope;
		NameScope _scope245 = nameScope;
		NameScope _scope246 = nameScope;
		NameScope _scope247 = nameScope;
		NameScope _scope248 = nameScope;
		NameScope _scope249 = nameScope;
		NameScope _scope250 = nameScope;
		NameScope _scope251 = nameScope;
		NameScope _scope252 = nameScope;
		NameScope _scope253 = nameScope;
		NameScope _scope254 = nameScope;
		NameScope _scope255 = nameScope;
		NameScope _scope256 = nameScope;
		NameScope _scope257 = nameScope;
		NameScope _scope258 = nameScope;
		NameScope _scope259 = nameScope;
		NameScope _scope260 = nameScope;
		NameScope _scope261 = nameScope;
		NameScope _scope262 = nameScope;
		NameScope _scope263 = nameScope;
		NameScope _scope264 = nameScope;
		NameScope _scope265 = nameScope;
		NameScope _scope266 = nameScope;
		NameScope _scope267 = nameScope;
		NameScope _scope268 = nameScope;
		NameScope _scope269 = nameScope;
		NameScope _scope270 = nameScope;
		NameScope _scope271 = nameScope;
		NameScope _scope272 = nameScope;
		NameScope _scope273 = nameScope;
		NameScope _scope274 = nameScope;
		NameScope _scope275 = nameScope;
		NameScope _scope276 = nameScope;
		NameScope _scope277 = nameScope;
		NameScope _scope278 = nameScope;
		NameScope _scope279 = nameScope;
		NameScope _scope280 = nameScope;
		NameScope _scope281 = nameScope;
		NameScope _scope282 = nameScope;
		NameScope _scope283 = nameScope;
		NameScope _scope284 = nameScope;
		NameScope _scope285 = nameScope;
		NameScope _scope286 = nameScope;
		NameScope _scope287 = nameScope;
		NameScope _scope288 = nameScope;
		NameScope _scope289 = nameScope;
		NameScope _scope290 = nameScope;
		NameScope _scope291 = nameScope;
		NameScope _scope292 = nameScope;
		NameScope _scope293 = nameScope;
		NameScope _scope294 = nameScope;
		NameScope _scope295 = nameScope;
		NameScope _scope296 = nameScope;
		NameScope _scope297 = nameScope;
		NameScope _scope298 = nameScope;
		NameScope _scope299 = nameScope;
		NameScope _scope300 = nameScope;
		NameScope _scope301 = nameScope;
		NameScope _scope302 = nameScope;
		NameScope _scope303 = nameScope;
		NameScope _scope304 = nameScope;
		NameScope _scope305 = nameScope;
		NameScope _scope306 = nameScope;
		NameScope _scope307 = nameScope;
		NameScope _scope308 = nameScope;
		NameScope _scope309 = nameScope;
		NameScope _scope310 = nameScope;
		NameScope _scope311 = nameScope;
		NameScope _scope312 = nameScope;
		NameScope _scope313 = nameScope;
		NameScope _scope314 = nameScope;
		NameScope _scope315 = nameScope;
		NameScope _scope316 = nameScope;
		NameScope _scope317 = nameScope;
		NameScope _scope318 = nameScope;
		NameScope _scope319 = nameScope;
		NameScope _scope320 = nameScope;
		NameScope _scope321 = nameScope;
		NameScope _scope322 = nameScope;
		NameScope _scope323 = nameScope;
		NameScope _scope324 = nameScope;
		NameScope _scope325 = nameScope;
		NameScope _scope326 = nameScope;
		NameScope _scope327 = nameScope;
		NameScope _scope328 = nameScope;
		NameScope _scope329 = nameScope;
		NameScope _scope330 = nameScope;
		NameScope _scope331 = nameScope;
		NameScope _scope332 = nameScope;
		NameScope _scope333 = nameScope;
		NameScope _scope334 = nameScope;
		NameScope _scope335 = nameScope;
		NameScope _scope336 = nameScope;
		NameScope _scope337 = nameScope;
		NameScope _scope338 = nameScope;
		NameScope _scope339 = nameScope;
		NameScope _scope340 = nameScope;
		NameScope _scope341 = nameScope;
		NameScope _scope342 = nameScope;
		NameScope _scope343 = nameScope;
		NameScope _scope344 = nameScope;
		NameScope _scope345 = nameScope;
		NameScope _scope346 = nameScope;
		NameScope _scope347 = nameScope;
		NameScope _scope348 = nameScope;
		NameScope _scope349 = nameScope;
		NameScope _scope350 = nameScope;
		NameScope _scope351 = nameScope;
		NameScope _scope352 = nameScope;
		NameScope _scope353 = nameScope;
		NameScope _scope354 = nameScope;
		NameScope _scope355 = nameScope;
		NameScope _scope356 = nameScope;
		NameScope _scope357 = nameScope;
		NameScope _scope358 = nameScope;
		NameScope _scope359 = nameScope;
		NameScope _scope360 = nameScope;
		NameScope _scope361 = nameScope;
		NameScope _scope362 = nameScope;
		NameScope _scope363 = nameScope;
		NameScope _scope364 = nameScope;
		NameScope _scope365 = nameScope;
		NameScope _scope366 = nameScope;
		NameScope _scope367 = nameScope;
		NameScope _scope368 = nameScope;
		NameScope _scope369 = nameScope;
		NameScope _scope370 = nameScope;
		NameScope _scope371 = nameScope;
		NameScope _scope372 = nameScope;
		NameScope _scope373 = nameScope;
		NameScope _scope374 = nameScope;
		NameScope _scope375 = nameScope;
		NameScope _scope376 = nameScope;
		NameScope _scope377 = nameScope;
		NameScope _scope378 = nameScope;
		NameScope _scope379 = nameScope;
		NameScope _scope380 = nameScope;
		NameScope _scope381 = nameScope;
		NameScope _scope382 = nameScope;
		NameScope _scope383 = nameScope;
		NameScope _scope384 = nameScope;
		NameScope _scope385 = nameScope;
		NameScope _scope386 = nameScope;
		NameScope _scope387 = nameScope;
		NameScope _scope388 = nameScope;
		NameScope _scope389 = nameScope;
		NameScope _scope390 = nameScope;
		NameScope _scope391 = nameScope;
		NameScope _scope392 = nameScope;
		NameScope _scope393 = nameScope;
		NameScope _scope394 = nameScope;
		NameScope _scope395 = nameScope;
		NameScope _scope396 = nameScope;
		NameScope _scope397 = nameScope;
		NameScope _scope398 = nameScope;
		NameScope _scope399 = nameScope;
		NameScope _scope400 = nameScope;
		NameScope _scope401 = nameScope;
		NameScope _scope402 = nameScope;
		NameScope _scope403 = nameScope;
		NameScope _scope404 = nameScope;
		NameScope _scope405 = nameScope;
		NameScope _scope406 = nameScope;
		NameScope _scope407 = nameScope;
		NameScope _scope408 = nameScope;
		NameScope _scope409 = nameScope;
		NameScope _scope410 = nameScope;
		NameScope _scope411 = nameScope;
		NameScope _scope412 = nameScope;
		NameScope _scope413 = nameScope;
		NameScope _scope414 = nameScope;
		NameScope _scope415 = nameScope;
		NameScope _scope416 = nameScope;
		NameScope _scope417 = nameScope;
		NameScope _scope418 = nameScope;
		NameScope _scope419 = nameScope;
		NameScope _scope420 = nameScope;
		NameScope _scope421 = nameScope;
		NameScope _scope422 = nameScope;
		NameScope _scope423 = nameScope;
		NameScope _scope424 = nameScope;
		NameScope _scope425 = nameScope;
		NameScope _scope426 = nameScope;
		NameScope _scope427 = nameScope;
		NameScope _scope428 = nameScope;
		NameScope _scope429 = nameScope;
		NameScope _scope430 = nameScope;
		NameScope _scope431 = nameScope;
		NameScope _scope432 = nameScope;
		NameScope _scope433 = nameScope;
		NameScope _scope434 = nameScope;
		NameScope _scope435 = nameScope;
		NameScope _scope436 = nameScope;
		NameScope _scope437 = nameScope;
		NameScope _scope438 = nameScope;
		NameScope _scope439 = nameScope;
		NameScope _scope440 = nameScope;
		NameScope _scope441 = nameScope;
		NameScope _scope442 = nameScope;
		NameScope _scope443 = nameScope;
		NameScope _scope444 = nameScope;
		NameScope _scope445 = nameScope;
		NameScope _scope446 = nameScope;
		NameScope _scope447 = nameScope;
		NameScope _scope448 = nameScope;
		NameScope _scope449 = nameScope;
		NameScope _scope450 = nameScope;
		NameScope _scope451 = nameScope;
		NameScope _scope452 = nameScope;
		NameScope _scope453 = nameScope;
		NameScope _scope454 = nameScope;
		NameScope _scope455 = nameScope;
		NameScope _scope456 = nameScope;
		NameScope _scope457 = nameScope;
		NameScope _scope458 = nameScope;
		NameScope _scope459 = nameScope;
		NameScope _scope460 = nameScope;
		NameScope _scope461 = nameScope;
		NameScope _scope462 = nameScope;
		NameScope _scope463 = nameScope;
		NameScope _scope464 = nameScope;
		NameScope _scope465 = nameScope;
		NameScope _scope466 = nameScope;
		NameScope _scope467 = nameScope;
		NameScope _scope468 = nameScope;
		NameScope _scope469 = nameScope;
		NameScope _scope470 = nameScope;
		NameScope _scope471 = nameScope;
		NameScope _scope472 = nameScope;
		NameScope _scope473 = nameScope;
		NameScope _scope474 = nameScope;
		NameScope _scope475 = nameScope;
		NameScope _scope476 = nameScope;
		NameScope _scope477 = nameScope;
		NameScope _scope478 = nameScope;
		NameScope _scope479 = nameScope;
		NameScope _scope480 = nameScope;
		NameScope _scope481 = nameScope;
		NameScope _scope482 = nameScope;
		NameScope _scope483 = nameScope;
		NameScope _scope484 = nameScope;
		NameScope _scope485 = nameScope;
		NameScope _scope486 = nameScope;
		NameScope _scope487 = nameScope;
		NameScope _scope488 = nameScope;
		NameScope _scope489 = nameScope;
		NameScope _scope490 = nameScope;
		NameScope _scope491 = nameScope;
		NameScope _scope492 = nameScope;
		NameScope _scope493 = nameScope;
		NameScope _scope494 = nameScope;
		NameScope _scope495 = nameScope;
		NameScope _scope496 = nameScope;
		NameScope _scope497 = nameScope;
		NameScope _scope498 = nameScope;
		NameScope _scope499 = nameScope;
		NameScope _scope500 = nameScope;
		NameScope _scope501 = nameScope;
		NameScope _scope502 = nameScope;
		NameScope _scope503 = nameScope;
		NameScope _scope504 = nameScope;
		NameScope _scope505 = nameScope;
		NameScope _scope506 = nameScope;
		NameScope _scope507 = nameScope;
		NameScope _scope508 = nameScope;
		NameScope _scope509 = nameScope;
		NameScope _scope510 = nameScope;
		NameScope _scope511 = nameScope;
		NameScope _scope512 = nameScope;
		NameScope _scope513 = nameScope;
		NameScope _scope514 = nameScope;
		NameScope _scope515 = nameScope;
		NameScope _scope516 = nameScope;
		NameScope _scope517 = nameScope;
		NameScope _scope518 = nameScope;
		NameScope _scope519 = nameScope;
		NameScope _scope520 = nameScope;
		NameScope _scope521 = nameScope;
		NameScope _scope522 = nameScope;
		NameScope _scope523 = nameScope;
		NameScope _scope524 = nameScope;
		NameScope _scope525 = nameScope;
		NameScope _scope526 = nameScope;
		NameScope _scope527 = nameScope;
		NameScope _scope528 = nameScope;
		NameScope _scope529 = nameScope;
		NameScope _scope530 = nameScope;
		NameScope _scope531 = nameScope;
		NameScope _scope532 = nameScope;
		NameScope _scope533 = nameScope;
		NameScope _scope534 = nameScope;
		NameScope _scope535 = nameScope;
		NameScope _scope536 = nameScope;
		NameScope _scope537 = nameScope;
		NameScope _scope538 = nameScope;
		NameScope _scope539 = nameScope;
		NameScope _scope540 = nameScope;
		NameScope _scope541 = nameScope;
		NameScope _scope542 = nameScope;
		NameScope _scope543 = nameScope;
		NameScope _scope544 = nameScope;
		NameScope _scope545 = nameScope;
		NameScope _scope546 = nameScope;
		NameScope _scope547 = nameScope;
		NameScope _scope548 = nameScope;
		NameScope _scope549 = nameScope;
		NameScope _scope550 = nameScope;
		NameScope _scope551 = nameScope;
		NameScope _scope552 = nameScope;
		NameScope _scope553 = nameScope;
		NameScope _scope554 = nameScope;
		NameScope _scope555 = nameScope;
		NameScope _scope556 = nameScope;
		NameScope _scope557 = nameScope;
		NameScope _scope558 = nameScope;
		NameScope _scope559 = nameScope;
		NameScope _scope560 = nameScope;
		NameScope _scope561 = nameScope;
		NameScope _scope562 = nameScope;
		NameScope _scope563 = nameScope;
		NameScope _scope564 = nameScope;
		NameScope _scope565 = nameScope;
		NameScope _scope566 = nameScope;
		NameScope _scope567 = nameScope;
		NameScope _scope568 = nameScope;
		NameScope _scope569 = nameScope;
		NameScope _scope570 = nameScope;
		NameScope _scope571 = nameScope;
		NameScope _scope572 = nameScope;
		NameScope _scope573 = nameScope;
		NameScope _scope574 = nameScope;
		NameScope _scope575 = nameScope;
		NameScope _scope576 = nameScope;
		NameScope _scope577 = nameScope;
		NameScope _scope578 = nameScope;
		NameScope _scope579 = nameScope;
		NameScope _scope580 = nameScope;
		NameScope _scope581 = nameScope;
		NameScope _scope582 = nameScope;
		NameScope _scope583 = nameScope;
		NameScope _scope584 = nameScope;
		NameScope _scope585 = nameScope;
		NameScope _scope586 = nameScope;
		NameScope _scope587 = nameScope;
		NameScope _scope588 = nameScope;
		object[] array7 = new object[0 + 6];
		array7[0] = dataTemplate;
		array7[1] = collectionView;
		array7[2] = grid;
		array7[3] = border;
		array7[4] = grid19;
		array7[5] = videoPage;
		object[] parentValues = array7;
		VideoJobPageBase root = videoPage;
		dataTemplate.LoadTemplate = delegate
		{
			NameScope nameScope5 = _scope0;
			NameScope nameScope6 = _scope1;
			NameScope nameScope7 = _scope2;
			NameScope nameScope8 = _scope3;
			NameScope nameScope9 = _scope4;
			NameScope nameScope10 = _scope5;
			NameScope nameScope11 = _scope6;
			NameScope nameScope12 = _scope7;
			NameScope nameScope13 = _scope8;
			NameScope nameScope14 = _scope9;
			NameScope nameScope15 = _scope10;
			NameScope nameScope16 = _scope11;
			NameScope nameScope17 = _scope12;
			NameScope nameScope18 = _scope13;
			NameScope nameScope19 = _scope14;
			NameScope nameScope20 = _scope15;
			NameScope nameScope21 = _scope16;
			NameScope nameScope22 = _scope17;
			NameScope nameScope23 = _scope18;
			NameScope nameScope24 = _scope19;
			NameScope nameScope25 = _scope20;
			NameScope nameScope26 = _scope21;
			NameScope nameScope27 = _scope22;
			NameScope nameScope28 = _scope23;
			NameScope nameScope29 = _scope24;
			NameScope nameScope30 = _scope25;
			NameScope nameScope31 = _scope26;
			NameScope nameScope32 = _scope27;
			NameScope nameScope33 = _scope28;
			NameScope nameScope34 = _scope29;
			NameScope nameScope35 = _scope30;
			NameScope nameScope36 = _scope31;
			NameScope nameScope37 = _scope32;
			NameScope nameScope38 = _scope33;
			NameScope nameScope39 = _scope34;
			NameScope nameScope40 = _scope35;
			NameScope nameScope41 = _scope36;
			NameScope nameScope42 = _scope37;
			NameScope nameScope43 = _scope38;
			NameScope nameScope44 = _scope39;
			NameScope nameScope45 = _scope40;
			NameScope nameScope46 = _scope41;
			NameScope nameScope47 = _scope42;
			NameScope nameScope48 = _scope43;
			NameScope nameScope49 = _scope44;
			NameScope nameScope50 = _scope45;
			NameScope nameScope51 = _scope46;
			NameScope nameScope52 = _scope47;
			NameScope nameScope53 = _scope48;
			NameScope nameScope54 = _scope49;
			NameScope nameScope55 = _scope50;
			NameScope nameScope56 = _scope51;
			NameScope nameScope57 = _scope52;
			NameScope nameScope58 = _scope53;
			NameScope nameScope59 = _scope54;
			NameScope nameScope60 = _scope55;
			NameScope nameScope61 = _scope56;
			NameScope nameScope62 = _scope57;
			NameScope nameScope63 = _scope58;
			NameScope nameScope64 = _scope59;
			NameScope nameScope65 = _scope60;
			NameScope nameScope66 = _scope61;
			NameScope nameScope67 = _scope62;
			NameScope nameScope68 = _scope63;
			NameScope nameScope69 = _scope64;
			NameScope nameScope70 = _scope65;
			NameScope nameScope71 = _scope66;
			NameScope nameScope72 = _scope67;
			NameScope nameScope73 = _scope68;
			NameScope nameScope74 = _scope69;
			NameScope nameScope75 = _scope70;
			NameScope nameScope76 = _scope71;
			NameScope nameScope77 = _scope72;
			NameScope nameScope78 = _scope73;
			NameScope nameScope79 = _scope74;
			NameScope nameScope80 = _scope75;
			NameScope nameScope81 = _scope76;
			NameScope nameScope82 = _scope77;
			NameScope nameScope83 = _scope78;
			NameScope nameScope84 = _scope79;
			NameScope nameScope85 = _scope80;
			NameScope nameScope86 = _scope81;
			NameScope nameScope87 = _scope82;
			NameScope nameScope88 = _scope83;
			NameScope nameScope89 = _scope84;
			NameScope nameScope90 = _scope85;
			NameScope nameScope91 = _scope86;
			NameScope nameScope92 = _scope87;
			NameScope nameScope93 = _scope88;
			NameScope nameScope94 = _scope89;
			NameScope nameScope95 = _scope90;
			NameScope nameScope96 = _scope91;
			NameScope nameScope97 = _scope92;
			NameScope nameScope98 = _scope93;
			NameScope nameScope99 = _scope94;
			NameScope nameScope100 = _scope95;
			NameScope nameScope101 = _scope96;
			NameScope nameScope102 = _scope97;
			NameScope nameScope103 = _scope98;
			NameScope nameScope104 = _scope99;
			NameScope nameScope105 = _scope100;
			NameScope nameScope106 = _scope101;
			NameScope nameScope107 = _scope102;
			NameScope nameScope108 = _scope103;
			NameScope nameScope109 = _scope104;
			NameScope nameScope110 = _scope105;
			NameScope nameScope111 = _scope106;
			NameScope nameScope112 = _scope107;
			NameScope nameScope113 = _scope108;
			NameScope nameScope114 = _scope109;
			NameScope nameScope115 = _scope110;
			NameScope nameScope116 = _scope111;
			NameScope nameScope117 = _scope112;
			NameScope nameScope118 = _scope113;
			NameScope nameScope119 = _scope114;
			NameScope nameScope120 = _scope115;
			NameScope nameScope121 = _scope116;
			NameScope nameScope122 = _scope117;
			NameScope nameScope123 = _scope118;
			NameScope nameScope124 = _scope119;
			NameScope nameScope125 = _scope120;
			NameScope nameScope126 = _scope121;
			NameScope nameScope127 = _scope122;
			NameScope nameScope128 = _scope123;
			NameScope nameScope129 = _scope124;
			NameScope nameScope130 = _scope125;
			NameScope nameScope131 = _scope126;
			NameScope nameScope132 = _scope127;
			NameScope nameScope133 = _scope128;
			NameScope nameScope134 = _scope129;
			NameScope nameScope135 = _scope130;
			NameScope nameScope136 = _scope131;
			NameScope nameScope137 = _scope132;
			NameScope nameScope138 = _scope133;
			NameScope nameScope139 = _scope134;
			NameScope nameScope140 = _scope135;
			NameScope nameScope141 = _scope136;
			NameScope nameScope142 = _scope137;
			NameScope nameScope143 = _scope138;
			NameScope nameScope144 = _scope139;
			NameScope nameScope145 = _scope140;
			NameScope nameScope146 = _scope141;
			NameScope nameScope147 = _scope142;
			NameScope nameScope148 = _scope143;
			NameScope nameScope149 = _scope144;
			NameScope nameScope150 = _scope145;
			NameScope nameScope151 = _scope146;
			NameScope nameScope152 = _scope147;
			NameScope nameScope153 = _scope148;
			NameScope nameScope154 = _scope149;
			NameScope nameScope155 = _scope150;
			NameScope nameScope156 = _scope151;
			NameScope nameScope157 = _scope152;
			NameScope nameScope158 = _scope153;
			NameScope nameScope159 = _scope154;
			NameScope nameScope160 = _scope155;
			NameScope nameScope161 = _scope156;
			NameScope nameScope162 = _scope157;
			NameScope nameScope163 = _scope158;
			NameScope nameScope164 = _scope159;
			NameScope nameScope165 = _scope160;
			NameScope nameScope166 = _scope161;
			NameScope nameScope167 = _scope162;
			NameScope nameScope168 = _scope163;
			NameScope nameScope169 = _scope164;
			NameScope nameScope170 = _scope165;
			NameScope nameScope171 = _scope166;
			NameScope nameScope172 = _scope167;
			NameScope nameScope173 = _scope168;
			NameScope nameScope174 = _scope169;
			NameScope nameScope175 = _scope170;
			NameScope nameScope176 = _scope171;
			NameScope nameScope177 = _scope172;
			NameScope nameScope178 = _scope173;
			NameScope nameScope179 = _scope174;
			NameScope nameScope180 = _scope175;
			NameScope nameScope181 = _scope176;
			NameScope nameScope182 = _scope177;
			NameScope nameScope183 = _scope178;
			NameScope nameScope184 = _scope179;
			NameScope nameScope185 = _scope180;
			NameScope nameScope186 = _scope181;
			NameScope nameScope187 = _scope182;
			NameScope nameScope188 = _scope183;
			NameScope nameScope189 = _scope184;
			NameScope nameScope190 = _scope185;
			NameScope nameScope191 = _scope186;
			NameScope nameScope192 = _scope187;
			NameScope nameScope193 = _scope188;
			NameScope nameScope194 = _scope189;
			NameScope nameScope195 = _scope190;
			NameScope nameScope196 = _scope191;
			NameScope nameScope197 = _scope192;
			NameScope nameScope198 = _scope193;
			NameScope nameScope199 = _scope194;
			NameScope nameScope200 = _scope195;
			NameScope nameScope201 = _scope196;
			NameScope nameScope202 = _scope197;
			NameScope nameScope203 = _scope198;
			NameScope nameScope204 = _scope199;
			NameScope nameScope205 = _scope200;
			NameScope nameScope206 = _scope201;
			NameScope nameScope207 = _scope202;
			NameScope nameScope208 = _scope203;
			NameScope nameScope209 = _scope204;
			NameScope nameScope210 = _scope205;
			NameScope nameScope211 = _scope206;
			NameScope nameScope212 = _scope207;
			NameScope nameScope213 = _scope208;
			NameScope nameScope214 = _scope209;
			NameScope nameScope215 = _scope210;
			NameScope nameScope216 = _scope211;
			NameScope nameScope217 = _scope212;
			NameScope nameScope218 = _scope213;
			NameScope nameScope219 = _scope214;
			NameScope nameScope220 = _scope215;
			NameScope nameScope221 = _scope216;
			NameScope nameScope222 = _scope217;
			NameScope nameScope223 = _scope218;
			NameScope nameScope224 = _scope219;
			NameScope nameScope225 = _scope220;
			NameScope nameScope226 = _scope221;
			NameScope nameScope227 = _scope222;
			NameScope nameScope228 = _scope223;
			NameScope nameScope229 = _scope224;
			NameScope nameScope230 = _scope225;
			NameScope nameScope231 = _scope226;
			NameScope nameScope232 = _scope227;
			NameScope nameScope233 = _scope228;
			NameScope nameScope234 = _scope229;
			NameScope nameScope235 = _scope230;
			NameScope nameScope236 = _scope231;
			NameScope nameScope237 = _scope232;
			NameScope nameScope238 = _scope233;
			NameScope nameScope239 = _scope234;
			NameScope nameScope240 = _scope235;
			NameScope nameScope241 = _scope236;
			NameScope nameScope242 = _scope237;
			NameScope nameScope243 = _scope238;
			NameScope nameScope244 = _scope239;
			NameScope nameScope245 = _scope240;
			NameScope nameScope246 = _scope241;
			NameScope nameScope247 = _scope242;
			NameScope nameScope248 = _scope243;
			NameScope nameScope249 = _scope244;
			NameScope nameScope250 = _scope245;
			NameScope nameScope251 = _scope246;
			NameScope nameScope252 = _scope247;
			NameScope nameScope253 = _scope248;
			NameScope nameScope254 = _scope249;
			NameScope nameScope255 = _scope250;
			NameScope nameScope256 = _scope251;
			NameScope nameScope257 = _scope252;
			NameScope nameScope258 = _scope253;
			NameScope nameScope259 = _scope254;
			NameScope nameScope260 = _scope255;
			NameScope nameScope261 = _scope256;
			NameScope nameScope262 = _scope257;
			NameScope nameScope263 = _scope258;
			NameScope nameScope264 = _scope259;
			NameScope nameScope265 = _scope260;
			NameScope nameScope266 = _scope261;
			NameScope nameScope267 = _scope262;
			NameScope nameScope268 = _scope263;
			NameScope nameScope269 = _scope264;
			NameScope nameScope270 = _scope265;
			NameScope nameScope271 = _scope266;
			NameScope nameScope272 = _scope267;
			NameScope nameScope273 = _scope268;
			NameScope nameScope274 = _scope269;
			NameScope nameScope275 = _scope270;
			NameScope nameScope276 = _scope271;
			NameScope nameScope277 = _scope272;
			NameScope nameScope278 = _scope273;
			NameScope nameScope279 = _scope274;
			NameScope nameScope280 = _scope275;
			NameScope nameScope281 = _scope276;
			NameScope nameScope282 = _scope277;
			NameScope nameScope283 = _scope278;
			NameScope nameScope284 = _scope279;
			NameScope nameScope285 = _scope280;
			NameScope nameScope286 = _scope281;
			NameScope nameScope287 = _scope282;
			NameScope nameScope288 = _scope283;
			NameScope nameScope289 = _scope284;
			NameScope nameScope290 = _scope285;
			NameScope nameScope291 = _scope286;
			NameScope nameScope292 = _scope287;
			NameScope nameScope293 = _scope288;
			NameScope nameScope294 = _scope289;
			NameScope nameScope295 = _scope290;
			NameScope nameScope296 = _scope291;
			NameScope nameScope297 = _scope292;
			NameScope nameScope298 = _scope293;
			NameScope nameScope299 = _scope294;
			NameScope nameScope300 = _scope295;
			NameScope nameScope301 = _scope296;
			NameScope nameScope302 = _scope297;
			NameScope nameScope303 = _scope298;
			NameScope nameScope304 = _scope299;
			NameScope nameScope305 = _scope300;
			NameScope nameScope306 = _scope301;
			NameScope nameScope307 = _scope302;
			NameScope nameScope308 = _scope303;
			NameScope nameScope309 = _scope304;
			NameScope nameScope310 = _scope305;
			NameScope nameScope311 = _scope306;
			NameScope nameScope312 = _scope307;
			NameScope nameScope313 = _scope308;
			NameScope nameScope314 = _scope309;
			NameScope nameScope315 = _scope310;
			NameScope nameScope316 = _scope311;
			NameScope nameScope317 = _scope312;
			NameScope nameScope318 = _scope313;
			NameScope nameScope319 = _scope314;
			NameScope nameScope320 = _scope315;
			NameScope nameScope321 = _scope316;
			NameScope nameScope322 = _scope317;
			NameScope nameScope323 = _scope318;
			NameScope nameScope324 = _scope319;
			NameScope nameScope325 = _scope320;
			NameScope nameScope326 = _scope321;
			NameScope nameScope327 = _scope322;
			NameScope nameScope328 = _scope323;
			NameScope nameScope329 = _scope324;
			NameScope nameScope330 = _scope325;
			NameScope nameScope331 = _scope326;
			NameScope nameScope332 = _scope327;
			NameScope nameScope333 = _scope328;
			NameScope nameScope334 = _scope329;
			NameScope nameScope335 = _scope330;
			NameScope nameScope336 = _scope331;
			NameScope nameScope337 = _scope332;
			NameScope nameScope338 = _scope333;
			NameScope nameScope339 = _scope334;
			NameScope nameScope340 = _scope335;
			NameScope nameScope341 = _scope336;
			NameScope nameScope342 = _scope337;
			NameScope nameScope343 = _scope338;
			NameScope nameScope344 = _scope339;
			NameScope nameScope345 = _scope340;
			NameScope nameScope346 = _scope341;
			NameScope nameScope347 = _scope342;
			NameScope nameScope348 = _scope343;
			NameScope nameScope349 = _scope344;
			NameScope nameScope350 = _scope345;
			NameScope nameScope351 = _scope346;
			NameScope nameScope352 = _scope347;
			NameScope nameScope353 = _scope348;
			NameScope nameScope354 = _scope349;
			NameScope nameScope355 = _scope350;
			NameScope nameScope356 = _scope351;
			NameScope nameScope357 = _scope352;
			NameScope nameScope358 = _scope353;
			NameScope nameScope359 = _scope354;
			NameScope nameScope360 = _scope355;
			NameScope nameScope361 = _scope356;
			NameScope nameScope362 = _scope357;
			NameScope nameScope363 = _scope358;
			NameScope nameScope364 = _scope359;
			NameScope nameScope365 = _scope360;
			NameScope nameScope366 = _scope361;
			NameScope nameScope367 = _scope362;
			NameScope nameScope368 = _scope363;
			NameScope nameScope369 = _scope364;
			NameScope nameScope370 = _scope365;
			NameScope nameScope371 = _scope366;
			NameScope nameScope372 = _scope367;
			NameScope nameScope373 = _scope368;
			NameScope nameScope374 = _scope369;
			NameScope nameScope375 = _scope370;
			NameScope nameScope376 = _scope371;
			NameScope nameScope377 = _scope372;
			NameScope nameScope378 = _scope373;
			NameScope nameScope379 = _scope374;
			NameScope nameScope380 = _scope375;
			NameScope nameScope381 = _scope376;
			NameScope nameScope382 = _scope377;
			NameScope nameScope383 = _scope378;
			NameScope nameScope384 = _scope379;
			NameScope nameScope385 = _scope380;
			NameScope nameScope386 = _scope381;
			NameScope nameScope387 = _scope382;
			NameScope nameScope388 = _scope383;
			NameScope nameScope389 = _scope384;
			NameScope nameScope390 = _scope385;
			NameScope nameScope391 = _scope386;
			NameScope nameScope392 = _scope387;
			NameScope nameScope393 = _scope388;
			NameScope nameScope394 = _scope389;
			NameScope nameScope395 = _scope390;
			NameScope nameScope396 = _scope391;
			NameScope nameScope397 = _scope392;
			NameScope nameScope398 = _scope393;
			NameScope nameScope399 = _scope394;
			NameScope nameScope400 = _scope395;
			NameScope nameScope401 = _scope396;
			NameScope nameScope402 = _scope397;
			NameScope nameScope403 = _scope398;
			NameScope nameScope404 = _scope399;
			NameScope nameScope405 = _scope400;
			NameScope nameScope406 = _scope401;
			NameScope nameScope407 = _scope402;
			NameScope nameScope408 = _scope403;
			NameScope nameScope409 = _scope404;
			NameScope nameScope410 = _scope405;
			NameScope nameScope411 = _scope406;
			NameScope nameScope412 = _scope407;
			NameScope nameScope413 = _scope408;
			NameScope nameScope414 = _scope409;
			NameScope nameScope415 = _scope410;
			NameScope nameScope416 = _scope411;
			NameScope nameScope417 = _scope412;
			NameScope nameScope418 = _scope413;
			NameScope nameScope419 = _scope414;
			NameScope nameScope420 = _scope415;
			NameScope nameScope421 = _scope416;
			NameScope nameScope422 = _scope417;
			NameScope nameScope423 = _scope418;
			NameScope nameScope424 = _scope419;
			NameScope nameScope425 = _scope420;
			NameScope nameScope426 = _scope421;
			NameScope nameScope427 = _scope422;
			NameScope nameScope428 = _scope423;
			NameScope nameScope429 = _scope424;
			NameScope nameScope430 = _scope425;
			NameScope nameScope431 = _scope426;
			NameScope nameScope432 = _scope427;
			NameScope nameScope433 = _scope428;
			NameScope nameScope434 = _scope429;
			NameScope nameScope435 = _scope430;
			NameScope nameScope436 = _scope431;
			NameScope nameScope437 = _scope432;
			NameScope nameScope438 = _scope433;
			NameScope nameScope439 = _scope434;
			NameScope nameScope440 = _scope435;
			NameScope nameScope441 = _scope436;
			NameScope nameScope442 = _scope437;
			NameScope nameScope443 = _scope438;
			NameScope nameScope444 = _scope439;
			NameScope nameScope445 = _scope440;
			NameScope nameScope446 = _scope441;
			NameScope nameScope447 = _scope442;
			NameScope nameScope448 = _scope443;
			NameScope nameScope449 = _scope444;
			NameScope nameScope450 = _scope445;
			NameScope nameScope451 = _scope446;
			NameScope nameScope452 = _scope447;
			NameScope nameScope453 = _scope448;
			NameScope nameScope454 = _scope449;
			NameScope nameScope455 = _scope450;
			NameScope nameScope456 = _scope451;
			NameScope nameScope457 = _scope452;
			NameScope nameScope458 = _scope453;
			NameScope nameScope459 = _scope454;
			NameScope nameScope460 = _scope455;
			NameScope nameScope461 = _scope456;
			NameScope nameScope462 = _scope457;
			NameScope nameScope463 = _scope458;
			NameScope nameScope464 = _scope459;
			NameScope nameScope465 = _scope460;
			NameScope nameScope466 = _scope461;
			NameScope nameScope467 = _scope462;
			NameScope nameScope468 = _scope463;
			NameScope nameScope469 = _scope464;
			NameScope nameScope470 = _scope465;
			NameScope nameScope471 = _scope466;
			NameScope nameScope472 = _scope467;
			NameScope nameScope473 = _scope468;
			NameScope nameScope474 = _scope469;
			NameScope nameScope475 = _scope470;
			NameScope nameScope476 = _scope471;
			NameScope nameScope477 = _scope472;
			NameScope nameScope478 = _scope473;
			NameScope nameScope479 = _scope474;
			NameScope nameScope480 = _scope475;
			NameScope nameScope481 = _scope476;
			NameScope nameScope482 = _scope477;
			NameScope nameScope483 = _scope478;
			NameScope nameScope484 = _scope479;
			NameScope nameScope485 = _scope480;
			NameScope nameScope486 = _scope481;
			NameScope nameScope487 = _scope482;
			NameScope nameScope488 = _scope483;
			NameScope nameScope489 = _scope484;
			NameScope nameScope490 = _scope485;
			NameScope nameScope491 = _scope486;
			NameScope nameScope492 = _scope487;
			NameScope nameScope493 = _scope488;
			NameScope nameScope494 = _scope489;
			NameScope nameScope495 = _scope490;
			NameScope nameScope496 = _scope491;
			NameScope nameScope497 = _scope492;
			NameScope nameScope498 = _scope493;
			NameScope nameScope499 = _scope494;
			NameScope nameScope500 = _scope495;
			NameScope nameScope501 = _scope496;
			NameScope nameScope502 = _scope497;
			NameScope nameScope503 = _scope498;
			NameScope nameScope504 = _scope499;
			NameScope nameScope505 = _scope500;
			NameScope nameScope506 = _scope501;
			NameScope nameScope507 = _scope502;
			NameScope nameScope508 = _scope503;
			NameScope nameScope509 = _scope504;
			NameScope nameScope510 = _scope505;
			NameScope nameScope511 = _scope506;
			NameScope nameScope512 = _scope507;
			NameScope nameScope513 = _scope508;
			NameScope nameScope514 = _scope509;
			NameScope nameScope515 = _scope510;
			NameScope nameScope516 = _scope511;
			NameScope nameScope517 = _scope512;
			NameScope nameScope518 = _scope513;
			NameScope nameScope519 = _scope514;
			NameScope nameScope520 = _scope515;
			NameScope nameScope521 = _scope516;
			NameScope nameScope522 = _scope517;
			NameScope nameScope523 = _scope518;
			NameScope nameScope524 = _scope519;
			NameScope nameScope525 = _scope520;
			NameScope nameScope526 = _scope521;
			NameScope nameScope527 = _scope522;
			NameScope nameScope528 = _scope523;
			NameScope nameScope529 = _scope524;
			NameScope nameScope530 = _scope525;
			NameScope nameScope531 = _scope526;
			NameScope nameScope532 = _scope527;
			NameScope nameScope533 = _scope528;
			NameScope nameScope534 = _scope529;
			NameScope nameScope535 = _scope530;
			NameScope nameScope536 = _scope531;
			NameScope nameScope537 = _scope532;
			NameScope nameScope538 = _scope533;
			NameScope nameScope539 = _scope534;
			NameScope nameScope540 = _scope535;
			NameScope nameScope541 = _scope536;
			NameScope nameScope542 = _scope537;
			NameScope nameScope543 = _scope538;
			NameScope nameScope544 = _scope539;
			NameScope nameScope545 = _scope540;
			NameScope nameScope546 = _scope541;
			NameScope nameScope547 = _scope542;
			NameScope nameScope548 = _scope543;
			NameScope nameScope549 = _scope544;
			NameScope nameScope550 = _scope545;
			NameScope nameScope551 = _scope546;
			NameScope nameScope552 = _scope547;
			NameScope nameScope553 = _scope548;
			NameScope nameScope554 = _scope549;
			NameScope nameScope555 = _scope550;
			NameScope nameScope556 = _scope551;
			NameScope nameScope557 = _scope552;
			NameScope nameScope558 = _scope553;
			NameScope nameScope559 = _scope554;
			NameScope nameScope560 = _scope555;
			NameScope nameScope561 = _scope556;
			NameScope nameScope562 = _scope557;
			NameScope nameScope563 = _scope558;
			NameScope nameScope564 = _scope559;
			NameScope nameScope565 = _scope560;
			NameScope nameScope566 = _scope561;
			NameScope nameScope567 = _scope562;
			NameScope nameScope568 = _scope563;
			NameScope nameScope569 = _scope564;
			NameScope nameScope570 = _scope565;
			NameScope nameScope571 = _scope566;
			NameScope nameScope572 = _scope567;
			NameScope nameScope573 = _scope568;
			NameScope nameScope574 = _scope569;
			NameScope nameScope575 = _scope570;
			NameScope nameScope576 = _scope571;
			NameScope nameScope577 = _scope572;
			NameScope nameScope578 = _scope573;
			NameScope nameScope579 = _scope574;
			NameScope nameScope580 = _scope575;
			NameScope nameScope581 = _scope576;
			NameScope nameScope582 = _scope577;
			NameScope nameScope583 = _scope578;
			NameScope nameScope584 = _scope579;
			NameScope nameScope585 = _scope580;
			NameScope nameScope586 = _scope581;
			NameScope nameScope587 = _scope582;
			NameScope nameScope588 = _scope583;
			NameScope nameScope589 = _scope584;
			NameScope nameScope590 = _scope585;
			NameScope nameScope591 = _scope586;
			NameScope nameScope592 = _scope587;
			NameScope nameScope593 = _scope588;
			BindingExtension bindingExtension = new BindingExtension();
			TapGestureRecognizer tapGestureRecognizer4 = new TapGestureRecognizer();
			BindingExtension bindingExtension2 = new BindingExtension();
			Microsoft.Maui.Controls.Image image2 = new Microsoft.Maui.Controls.Image();
			BindingExtension bindingExtension3 = new BindingExtension();
			Label label32 = new Label();
			BindingExtension bindingExtension4 = new BindingExtension();
			BindingExtension bindingExtension5 = new BindingExtension();
			Label label33 = new Label();
			VerticalStackLayout verticalStackLayout15 = new VerticalStackLayout();
			StaticResourceExtension staticResourceExtension64 = new StaticResourceExtension();
			StaticResourceExtension staticResourceExtension65 = new StaticResourceExtension();
			BindingExtension bindingExtension6 = new BindingExtension();
			TapGestureRecognizer tapGestureRecognizer5 = new TapGestureRecognizer();
			StaticResourceExtension staticResourceExtension66 = new StaticResourceExtension();
			Label label34 = new Label();
			Border border10 = new Border();
			Grid grid20 = new Grid();
			NameScope nameScope594 = new NameScope();
			NameScope.SetNameScope(grid20, nameScope594);
			tapGestureRecognizer4.transientNamescope = nameScope594;
			image2.transientNamescope = nameScope594;
			verticalStackLayout15.transientNamescope = nameScope594;
			label32.transientNamescope = nameScope594;
			label33.transientNamescope = nameScope594;
			border10.transientNamescope = nameScope594;
			tapGestureRecognizer5.transientNamescope = nameScope594;
			label34.transientNamescope = nameScope594;
			grid20.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(0.0, 4.0));
			grid20.SetValue(VisualElement.MinimumHeightRequestProperty, 56.0);
			grid20.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
			grid20.SetValue(Grid.ColumnSpacingProperty, 12.0);
			tapGestureRecognizer4.Tapped += root.SelectItem_Tapped;
			bindingExtension.Path = ".";
			BindingBase binding = ((IMarkupExtension<BindingBase>)bindingExtension).ProvideValue((IServiceProvider)null);
			tapGestureRecognizer4.SetBinding(TapGestureRecognizer.CommandParameterProperty, binding);
			grid20.GestureRecognizers.Add(tapGestureRecognizer4);
			image2.SetValue(Grid.ColumnProperty, 0);
			bindingExtension2.Path = "Thumb";
			BindingBase binding2 = ((IMarkupExtension<BindingBase>)bindingExtension2).ProvideValue((IServiceProvider)null);
			image2.SetBinding(Microsoft.Maui.Controls.Image.SourceProperty, binding2);
			image2.SetValue(VisualElement.WidthRequestProperty, 60.0);
			image2.SetValue(VisualElement.HeightRequestProperty, 42.0);
			image2.SetValue(Microsoft.Maui.Controls.Image.AspectProperty, Aspect.AspectFill);
			Border v2Thumb2 = new Border();
			v2Thumb2.SetValue(VisualElement.WidthRequestProperty, 60.0);
			v2Thumb2.SetValue(VisualElement.HeightRequestProperty, 42.0);
			DesignV2.BindBg(v2Thumb2, "Surface2");
			v2Thumb2.SetValue(Border.StrokeThicknessProperty, 0.0);
			v2Thumb2.SetValue(Border.PaddingProperty, new Thickness(0.0));
			v2Thumb2.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(8.0, 8.0, 8.0, 8.0)
			});
			v2Thumb2.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			v2Thumb2.SetValue(Border.ContentProperty, image2);
			Grid.SetColumn(v2Thumb2, 0);
			grid20.Children.Add(v2Thumb2);
			verticalStackLayout15.SetValue(Grid.ColumnProperty, 1);
			verticalStackLayout15.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			verticalStackLayout15.SetValue(StackBase.SpacingProperty, 2.0);
			bindingExtension3.Path = "NameDisplay";
			BindingBase binding3 = ((IMarkupExtension<BindingBase>)bindingExtension3).ProvideValue((IServiceProvider)null);
			label32.SetBinding(Label.TextProperty, binding3);
			label32.SetValue(Label.FontSizeProperty, 14.0);
			label32.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
			label32.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
			label32.SetValue(Label.MaxLinesProperty, 1);
			verticalStackLayout15.Children.Add(label32);
			bindingExtension4.Path = "Status";
			BindingBase binding4 = ((IMarkupExtension<BindingBase>)bindingExtension4).ProvideValue((IServiceProvider)null);
			label33.SetBinding(Label.TextProperty, binding4);
			label33.SetValue(Label.FontSizeProperty, 12.0);
			bindingExtension5.Path = "StatusColor";
			BindingBase binding5 = ((IMarkupExtension<BindingBase>)bindingExtension5).ProvideValue((IServiceProvider)null);
			label33.SetBinding(Label.TextColorProperty, binding5);
			label33.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
			label33.SetValue(Label.MaxLinesProperty, 1);
			verticalStackLayout15.Children.Add(label33);
			grid20.Children.Add(verticalStackLayout15);
			border10.SetValue(Grid.ColumnProperty, 2);
			border10.SetValue(VisualElement.WidthRequestProperty, 48.0);
			border10.SetValue(VisualElement.HeightRequestProperty, 48.0);
			staticResourceExtension64.Key = "CardBorder";
			XamlServiceProvider xamlServiceProvider7 = new XamlServiceProvider();
			Type? typeFromHandle13 = typeof(IProvideValueTarget);
			int length;
			object[] array8 = new object[(length = parentValues.Length) + 2];
			Array.Copy(parentValues, 0, array8, 2, length);
			array8[0] = border10;
			array8[1] = grid20;
			object service7;
			xamlServiceProvider7.Add(typeFromHandle13, service7 = new SimpleValueTargetProvider(array8, Border.StrokeProperty, new NameScope[9] { nameScope594, nameScope594, nameScope594, nameScope77, nameScope73, nameScope62, nameScope52, nameScope22, nameScope5 }, notused: false));
			xamlServiceProvider7.Add(typeof(IReferenceProvider), service7);
			Type? typeFromHandle14 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver7 = new XmlNamespaceResolver();
			xmlNamespaceResolver7.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver7.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver7.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider7.Add(typeFromHandle14, new XamlTypeResolver(xmlNamespaceResolver7, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_1).Assembly));
			xamlServiceProvider7.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(63, 41)));
			object obj7 = ((IMarkupExtension)staticResourceExtension64).ProvideValue((IServiceProvider)xamlServiceProvider7);
			border10.SetValue(Border.StrokeProperty, (obj7 == null || !typeof(BindingBase).IsAssignableFrom(obj7.GetType())) ? obj7 : obj7);
			border10.SetValue(Border.StrokeThicknessProperty, 1.0);
			border10.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
			});
			staticResourceExtension65.Key = "CardBg";
			XamlServiceProvider xamlServiceProvider8 = new XamlServiceProvider();
			Type? typeFromHandle15 = typeof(IProvideValueTarget);
			int length2;
			object[] array9 = new object[(length2 = parentValues.Length) + 2];
			Array.Copy(parentValues, 0, array9, 2, length2);
			array9[0] = border10;
			array9[1] = grid20;
			object service8;
			xamlServiceProvider8.Add(typeFromHandle15, service8 = new SimpleValueTargetProvider(array9, VisualElement.BackgroundColorProperty, new NameScope[9] { nameScope594, nameScope594, nameScope594, nameScope77, nameScope73, nameScope62, nameScope52, nameScope22, nameScope5 }, notused: false));
			xamlServiceProvider8.Add(typeof(IReferenceProvider), service8);
			Type? typeFromHandle16 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver8 = new XmlNamespaceResolver();
			xmlNamespaceResolver8.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver8.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver8.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider8.Add(typeFromHandle16, new XamlTypeResolver(xmlNamespaceResolver8, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_1).Assembly));
			xamlServiceProvider8.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(64, 73)));
			object obj8 = ((IMarkupExtension)staticResourceExtension65).ProvideValue((IServiceProvider)xamlServiceProvider8);
			border10.SetValue(VisualElement.BackgroundColorProperty, (obj8 == null || !typeof(BindingBase).IsAssignableFrom(obj8.GetType())) ? obj8 : obj8);
			border10.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border10.BackgroundColor = Colors.Transparent;
			border10.Background = Microsoft.Maui.Controls.Brush.Transparent;
			border10.SetValue(Border.StrokeThicknessProperty, 0.0);
			border10.SetValue(Border.PaddingProperty, new Thickness(0.0));
			border10.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(22.0, 22.0, 22.0, 22.0)
			});
			tapGestureRecognizer5.Tapped += root.RemoveItem_Tapped;
			bindingExtension6.Path = ".";
			BindingBase binding6 = ((IMarkupExtension<BindingBase>)bindingExtension6).ProvideValue((IServiceProvider)null);
			tapGestureRecognizer5.SetBinding(TapGestureRecognizer.CommandParameterProperty, binding6);
			border10.GestureRecognizers.Add(tapGestureRecognizer5);
			label34.SetValue(Label.TextProperty, "✕");
			staticResourceExtension66.Key = "Gray400";
			XamlServiceProvider xamlServiceProvider9 = new XamlServiceProvider();
			Type? typeFromHandle17 = typeof(IProvideValueTarget);
			int length3;
			object[] array10 = new object[(length3 = parentValues.Length) + 3];
			Array.Copy(parentValues, 0, array10, 3, length3);
			array10[0] = label34;
			array10[1] = border10;
			array10[2] = grid20;
			object service9;
			xamlServiceProvider9.Add(typeFromHandle17, service9 = new SimpleValueTargetProvider(array10, Label.TextColorProperty, new NameScope[10] { nameScope594, nameScope594, nameScope594, nameScope594, nameScope77, nameScope73, nameScope62, nameScope52, nameScope22, nameScope5 }, notused: false));
			xamlServiceProvider9.Add(typeof(IReferenceProvider), service9);
			Type? typeFromHandle18 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver9 = new XmlNamespaceResolver();
			xmlNamespaceResolver9.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver9.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver9.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider9.Add(typeFromHandle18, new XamlTypeResolver(xmlNamespaceResolver9, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_1).Assembly));
			xamlServiceProvider9.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(69, 53)));
			object obj9 = ((IMarkupExtension)staticResourceExtension66).ProvideValue((IServiceProvider)xamlServiceProvider9);
			label34.SetValue(Label.TextColorProperty, (obj9 == null || !typeof(BindingBase).IsAssignableFrom(obj9.GetType())) ? obj9 : obj9);
			DesignV2.BindText(label34, "TextTertiary");
			label34.SetValue(Label.FontSizeProperty, 15.0);
			label34.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			label34.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			Microsoft.Maui.Controls.Image v2Trash2 = new Microsoft.Maui.Controls.Image();
			v2Trash2.StyleId = "ALHDeleteIcon";
			v2Trash2.SetValue(Microsoft.Maui.Controls.Image.SourceProperty, ImageSource.FromFile("icon_delete.png"));
			v2Trash2.SetValue(VisualElement.WidthRequestProperty, 20.0);
			v2Trash2.SetValue(VisualElement.HeightRequestProperty, 20.0);
			v2Trash2.SetValue(Microsoft.Maui.Controls.Image.AspectProperty, Aspect.AspectFit);
			v2Trash2.SetValue(View.InputTransparentProperty, true);
			v2Trash2.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			v2Trash2.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			label34.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
			border10.SetValue(Border.ContentProperty, v2Trash2);
			border10.SetValue(SemanticProperties.DescriptionProperty, "移除这个视频");
			border10.SetValue(SemanticProperties.HintProperty, "从列表移除，并删除这个视频的临时文件");
			grid20.Children.Add(border10);
			return grid20;
		};
		collectionView.SetValue(ItemsView.ItemTemplateProperty, dataTemplate);
		grid.Children.Add(collectionView);
		activityIndicator.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		activityIndicator.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
		activityIndicator.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		staticResourceExtension7.Key = "Primary";
		XamlServiceProvider xamlServiceProvider10 = new XamlServiceProvider();
		Type? typeFromHandle19 = typeof(IProvideValueTarget);
		object[] array11 = new object[0 + 5];
		array11[0] = activityIndicator;
		array11[1] = grid;
		array11[2] = border;
		array11[3] = grid19;
		array11[4] = videoPage;
		object service10;
		xamlServiceProvider10.Add(typeFromHandle19, service10 = new SimpleValueTargetProvider(array11, ActivityIndicator.ColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider10.Add(typeof(IReferenceProvider), service10);
		Type? typeFromHandle20 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver10 = new XmlNamespaceResolver();
		xmlNamespaceResolver10.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver10.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver10.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider10.Add(typeFromHandle20, new XamlTypeResolver(xmlNamespaceResolver10, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider10.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(78, 36)));
		object obj10 = ((IMarkupExtension)staticResourceExtension7).ProvideValue((IServiceProvider)xamlServiceProvider10);
		activityIndicator.SetValue(ActivityIndicator.ColorProperty, (obj10 == null || !typeof(BindingBase).IsAssignableFrom(obj10.GetType())) ? obj10 : obj10);
		activityIndicator.SetValue(VisualElement.HeightRequestProperty, 52.0);
		activityIndicator.SetValue(VisualElement.WidthRequestProperty, 52.0);
		grid.Children.Add(activityIndicator);
		border.SetValue(Border.ContentProperty, grid);
		grid19.Children.Add(border);
		scrollView2.SetValue(Grid.RowProperty, 2);
		scrollView2.SetValue(ScrollView.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Never);
		verticalStackLayout10.SetValue(StackBase.SpacingProperty, 8.0);
		staticResourceExtension8.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider11 = new XamlServiceProvider();
		Type? typeFromHandle21 = typeof(IProvideValueTarget);
		object[] array12 = new object[0 + 5];
		array12[0] = border2;
		array12[1] = verticalStackLayout10;
		array12[2] = scrollView2;
		array12[3] = grid19;
		array12[4] = videoPage;
		object service11;
		xamlServiceProvider11.Add(typeFromHandle21, service11 = new SimpleValueTargetProvider(array12, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider11.Add(typeof(IReferenceProvider), service11);
		Type? typeFromHandle22 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver11 = new XmlNamespaceResolver();
		xmlNamespaceResolver11.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver11.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver11.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider11.Add(typeFromHandle22, new XamlTypeResolver(xmlNamespaceResolver11, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider11.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(88, 48)));
		object obj11 = ((IMarkupExtension)staticResourceExtension8).ProvideValue((IServiceProvider)xamlServiceProvider11);
		border2.SetValue(Border.StrokeProperty, (obj11 == null || !typeof(BindingBase).IsAssignableFrom(obj11.GetType())) ? obj11 : obj11);
		staticResourceExtension9.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider12 = new XamlServiceProvider();
		Type? typeFromHandle23 = typeof(IProvideValueTarget);
		object[] array13 = new object[0 + 5];
		array13[0] = border2;
		array13[1] = verticalStackLayout10;
		array13[2] = scrollView2;
		array13[3] = grid19;
		array13[4] = videoPage;
		object service12;
		xamlServiceProvider12.Add(typeFromHandle23, service12 = new SimpleValueTargetProvider(array13, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider12.Add(typeof(IReferenceProvider), service12);
		Type? typeFromHandle24 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver12 = new XmlNamespaceResolver();
		xmlNamespaceResolver12.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver12.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver12.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider12.Add(typeFromHandle24, new XamlTypeResolver(xmlNamespaceResolver12, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider12.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(88, 85)));
		object obj12 = ((IMarkupExtension)staticResourceExtension9).ProvideValue((IServiceProvider)xamlServiceProvider12);
		border2.SetValue(VisualElement.BackgroundColorProperty, (obj12 == null || !typeof(BindingBase).IsAssignableFrom(obj12.GetType())) ? obj12 : obj12);
		border2.SetValue(Border.StrokeThicknessProperty, 1.0);
		border2.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border2.SetValue(Border.PaddingProperty, new Thickness(16.0));
		border2.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		verticalStackLayout3.SetValue(StackBase.SpacingProperty, 4.0);
		label3.SetValue(Label.TextProperty, "视频信息");
		label3.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension10.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider13 = new XamlServiceProvider();
		Type? typeFromHandle25 = typeof(IProvideValueTarget);
		object[] array14 = new object[0 + 7];
		array14[0] = label3;
		array14[1] = verticalStackLayout3;
		array14[2] = border2;
		array14[3] = verticalStackLayout10;
		array14[4] = scrollView2;
		array14[5] = grid19;
		array14[6] = videoPage;
		object service13;
		xamlServiceProvider13.Add(typeFromHandle25, service13 = new SimpleValueTargetProvider(array14, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider13.Add(typeof(IReferenceProvider), service13);
		Type? typeFromHandle26 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver13 = new XmlNamespaceResolver();
		xmlNamespaceResolver13.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver13.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver13.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider13.Add(typeFromHandle26, new XamlTypeResolver(xmlNamespaceResolver13, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider13.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(91, 58)));
		object obj13 = ((IMarkupExtension)staticResourceExtension10).ProvideValue((IServiceProvider)xamlServiceProvider13);
		label3.SetValue(Label.TextColorProperty, (obj13 == null || !typeof(BindingBase).IsAssignableFrom(obj13.GetType())) ? obj13 : obj13);
		verticalStackLayout3.Children.Add(label3);
		label4.SetValue(Label.TextProperty, "");
		label4.SetValue(Label.FontSizeProperty, 12.0);
		staticResourceExtension11.Key = "Gray300";
		XamlServiceProvider xamlServiceProvider14 = new XamlServiceProvider();
		Type? typeFromHandle27 = typeof(IProvideValueTarget);
		object[] array15 = new object[0 + 7];
		array15[0] = label4;
		array15[1] = verticalStackLayout3;
		array15[2] = border2;
		array15[3] = verticalStackLayout10;
		array15[4] = scrollView2;
		array15[5] = grid19;
		array15[6] = videoPage;
		object service14;
		xamlServiceProvider14.Add(typeFromHandle27, service14 = new SimpleValueTargetProvider(array15, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider14.Add(typeof(IReferenceProvider), service14);
		Type? typeFromHandle28 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver14 = new XmlNamespaceResolver();
		xmlNamespaceResolver14.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver14.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver14.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider14.Add(typeFromHandle28, new XamlTypeResolver(xmlNamespaceResolver14, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider14.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(92, 77)));
		object obj14 = ((IMarkupExtension)staticResourceExtension11).ProvideValue((IServiceProvider)xamlServiceProvider14);
		label4.SetValue(Label.TextColorProperty, (obj14 == null || !typeof(BindingBase).IsAssignableFrom(obj14.GetType())) ? obj14 : obj14);
		label4.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		verticalStackLayout3.Children.Add(label4);
		border2.SetValue(Border.ContentProperty, verticalStackLayout3);
		verticalStackLayout10.Children.Add(border2);
		staticResourceExtension12.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider15 = new XamlServiceProvider();
		Type? typeFromHandle29 = typeof(IProvideValueTarget);
		object[] array16 = new object[0 + 5];
		array16[0] = border3;
		array16[1] = verticalStackLayout10;
		array16[2] = scrollView2;
		array16[3] = grid19;
		array16[4] = videoPage;
		object service15;
		xamlServiceProvider15.Add(typeFromHandle29, service15 = new SimpleValueTargetProvider(array16, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider15.Add(typeof(IReferenceProvider), service15);
		Type? typeFromHandle30 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver15 = new XmlNamespaceResolver();
		xmlNamespaceResolver15.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver15.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver15.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider15.Add(typeFromHandle30, new XamlTypeResolver(xmlNamespaceResolver15, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider15.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(102, 25)));
		object obj15 = ((IMarkupExtension)staticResourceExtension12).ProvideValue((IServiceProvider)xamlServiceProvider15);
		border3.SetValue(Border.StrokeProperty, (obj15 == null || !typeof(BindingBase).IsAssignableFrom(obj15.GetType())) ? obj15 : obj15);
		staticResourceExtension13.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider16 = new XamlServiceProvider();
		Type? typeFromHandle31 = typeof(IProvideValueTarget);
		object[] array17 = new object[0 + 5];
		array17[0] = border3;
		array17[1] = verticalStackLayout10;
		array17[2] = scrollView2;
		array17[3] = grid19;
		array17[4] = videoPage;
		object service16;
		xamlServiceProvider16.Add(typeFromHandle31, service16 = new SimpleValueTargetProvider(array17, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider16.Add(typeof(IReferenceProvider), service16);
		Type? typeFromHandle32 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver16 = new XmlNamespaceResolver();
		xmlNamespaceResolver16.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver16.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver16.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider16.Add(typeFromHandle32, new XamlTypeResolver(xmlNamespaceResolver16, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider16.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(102, 62)));
		object obj16 = ((IMarkupExtension)staticResourceExtension13).ProvideValue((IServiceProvider)xamlServiceProvider16);
		border3.SetValue(VisualElement.BackgroundColorProperty, (obj16 == null || !typeof(BindingBase).IsAssignableFrom(obj16.GetType())) ? obj16 : obj16);
		border3.SetValue(Border.StrokeThicknessProperty, 1.0);
		border3.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border3.SetValue(Border.PaddingProperty, new Thickness(16.0));
		verticalStackLayout4.SetValue(StackBase.SpacingProperty, 4.0);
		label5.SetValue(Label.TextProperty, "超分(输出倍率)");
		label5.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension14.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider17 = new XamlServiceProvider();
		Type? typeFromHandle33 = typeof(IProvideValueTarget);
		object[] array18 = new object[0 + 7];
		array18[0] = label5;
		array18[1] = verticalStackLayout4;
		array18[2] = border3;
		array18[3] = verticalStackLayout10;
		array18[4] = scrollView2;
		array18[5] = grid19;
		array18[6] = videoPage;
		object service17;
		xamlServiceProvider17.Add(typeFromHandle33, service17 = new SimpleValueTargetProvider(array18, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider17.Add(typeof(IReferenceProvider), service17);
		Type? typeFromHandle34 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver17 = new XmlNamespaceResolver();
		xmlNamespaceResolver17.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver17.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver17.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider17.Add(typeFromHandle34, new XamlTypeResolver(xmlNamespaceResolver17, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider17.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(105, 62)));
		object obj17 = ((IMarkupExtension)staticResourceExtension14).ProvideValue((IServiceProvider)xamlServiceProvider17);
		label5.SetValue(Label.TextColorProperty, (obj17 == null || !typeof(BindingBase).IsAssignableFrom(obj17.GetType())) ? obj17 : obj17);
		verticalStackLayout4.Children.Add(label5);
		verticalStackLayout4.Children.Add(pillGroup);
		label6.SetValue(Label.TextProperty, "超分模型");
		label6.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension15.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider18 = new XamlServiceProvider();
		Type? typeFromHandle35 = typeof(IProvideValueTarget);
		object[] array19 = new object[0 + 7];
		array19[0] = label6;
		array19[1] = verticalStackLayout4;
		array19[2] = border3;
		array19[3] = verticalStackLayout10;
		array19[4] = scrollView2;
		array19[5] = grid19;
		array19[6] = videoPage;
		object service18;
		xamlServiceProvider18.Add(typeFromHandle35, service18 = new SimpleValueTargetProvider(array19, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider18.Add(typeof(IReferenceProvider), service18);
		Type? typeFromHandle36 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver18 = new XmlNamespaceResolver();
		xmlNamespaceResolver18.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver18.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver18.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider18.Add(typeFromHandle36, new XamlTypeResolver(xmlNamespaceResolver18, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider18.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(107, 58)));
		object obj18 = ((IMarkupExtension)staticResourceExtension15).ProvideValue((IServiceProvider)xamlServiceProvider18);
		label6.SetValue(Label.TextColorProperty, (obj18 == null || !typeof(BindingBase).IsAssignableFrom(obj18.GetType())) ? obj18 : obj18);
		verticalStackLayout4.Children.Add(label6);
		verticalStackLayout4.Children.Add(pillGroup2);
		border3.SetValue(Border.ContentProperty, verticalStackLayout4);
		// 超分页:只挂「超分」参数卡;补帧卡与去重卡属于补帧页,不在本页可视树里。
		if (!IsInterpPage)
		{
			verticalStackLayout10.Children.Add(border3);
		}
		staticResourceExtension16.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider19 = new XamlServiceProvider();
		Type? typeFromHandle37 = typeof(IProvideValueTarget);
		object[] array20 = new object[0 + 5];
		array20[0] = border4;
		array20[1] = verticalStackLayout10;
		array20[2] = scrollView2;
		array20[3] = grid19;
		array20[4] = videoPage;
		object service19;
		xamlServiceProvider19.Add(typeFromHandle37, service19 = new SimpleValueTargetProvider(array20, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider19.Add(typeof(IReferenceProvider), service19);
		Type? typeFromHandle38 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver19 = new XmlNamespaceResolver();
		xmlNamespaceResolver19.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver19.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver19.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider19.Add(typeFromHandle38, new XamlTypeResolver(xmlNamespaceResolver19, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider19.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(112, 25)));
		object obj19 = ((IMarkupExtension)staticResourceExtension16).ProvideValue((IServiceProvider)xamlServiceProvider19);
		border4.SetValue(Border.StrokeProperty, (obj19 == null || !typeof(BindingBase).IsAssignableFrom(obj19.GetType())) ? obj19 : obj19);
		staticResourceExtension17.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider20 = new XamlServiceProvider();
		Type? typeFromHandle39 = typeof(IProvideValueTarget);
		object[] array21 = new object[0 + 5];
		array21[0] = border4;
		array21[1] = verticalStackLayout10;
		array21[2] = scrollView2;
		array21[3] = grid19;
		array21[4] = videoPage;
		object service20;
		xamlServiceProvider20.Add(typeFromHandle39, service20 = new SimpleValueTargetProvider(array21, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider20.Add(typeof(IReferenceProvider), service20);
		Type? typeFromHandle40 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver20 = new XmlNamespaceResolver();
		xmlNamespaceResolver20.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver20.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver20.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider20.Add(typeFromHandle40, new XamlTypeResolver(xmlNamespaceResolver20, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider20.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(112, 62)));
		object obj20 = ((IMarkupExtension)staticResourceExtension17).ProvideValue((IServiceProvider)xamlServiceProvider20);
		border4.SetValue(VisualElement.BackgroundColorProperty, (obj20 == null || !typeof(BindingBase).IsAssignableFrom(obj20.GetType())) ? obj20 : obj20);
		border4.SetValue(Border.StrokeThicknessProperty, 1.0);
		border4.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border4.SetValue(Border.PaddingProperty, new Thickness(16.0));
		verticalStackLayout5.SetValue(StackBase.SpacingProperty, 4.0);
		label7.SetValue(Label.TextProperty, "补帧(倍数)");
		label7.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension18.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider21 = new XamlServiceProvider();
		Type? typeFromHandle41 = typeof(IProvideValueTarget);
		object[] array22 = new object[0 + 7];
		array22[0] = label7;
		array22[1] = verticalStackLayout5;
		array22[2] = border4;
		array22[3] = verticalStackLayout10;
		array22[4] = scrollView2;
		array22[5] = grid19;
		array22[6] = videoPage;
		object service21;
		xamlServiceProvider21.Add(typeFromHandle41, service21 = new SimpleValueTargetProvider(array22, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider21.Add(typeof(IReferenceProvider), service21);
		Type? typeFromHandle42 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver21 = new XmlNamespaceResolver();
		xmlNamespaceResolver21.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver21.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver21.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider21.Add(typeFromHandle42, new XamlTypeResolver(xmlNamespaceResolver21, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider21.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(115, 60)));
		object obj21 = ((IMarkupExtension)staticResourceExtension18).ProvideValue((IServiceProvider)xamlServiceProvider21);
		label7.SetValue(Label.TextColorProperty, (obj21 == null || !typeof(BindingBase).IsAssignableFrom(obj21.GetType())) ? obj21 : obj21);
		verticalStackLayout5.Children.Add(label7);
		verticalStackLayout5.Children.Add(pillGroup3);
		grid2.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid2.SetValue(Grid.ColumnSpacingProperty, 10.0);
		label8.SetValue(Label.TextProperty, "补帧算法");
		staticResourceExtension19.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider22 = new XamlServiceProvider();
		Type? typeFromHandle43 = typeof(IProvideValueTarget);
		object[] array23 = new object[0 + 8];
		array23[0] = label8;
		array23[1] = grid2;
		array23[2] = verticalStackLayout5;
		array23[3] = border4;
		array23[4] = verticalStackLayout10;
		array23[5] = scrollView2;
		array23[6] = grid19;
		array23[7] = videoPage;
		object service22;
		xamlServiceProvider22.Add(typeFromHandle43, service22 = new SimpleValueTargetProvider(array23, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider22.Add(typeof(IReferenceProvider), service22);
		Type? typeFromHandle44 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver22 = new XmlNamespaceResolver();
		xmlNamespaceResolver22.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver22.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver22.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider22.Add(typeFromHandle44, new XamlTypeResolver(xmlNamespaceResolver22, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider22.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(123, 48)));
		object obj22 = ((IMarkupExtension)staticResourceExtension19).ProvideValue((IServiceProvider)xamlServiceProvider22);
		label8.SetValue(VisualElement.StyleProperty, (obj22 == null || !typeof(BindingBase).IsAssignableFrom(obj22.GetType())) ? obj22 : obj22);
		label8.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid2.Children.Add(label8);
		picker.SetValue(Grid.ColumnProperty, 1);
		picker.SetValue(Picker.FontSizeProperty, 13.0);
		picker.SetDynamicResource(Picker.TextColorProperty, "TextPrimary");
		staticResourceExtension20.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider23 = new XamlServiceProvider();
		Type? typeFromHandle45 = typeof(IProvideValueTarget);
		object[] array24 = new object[0 + 8];
		array24[0] = picker;
		array24[1] = grid2;
		array24[2] = verticalStackLayout5;
		array24[3] = border4;
		array24[4] = verticalStackLayout10;
		array24[5] = scrollView2;
		array24[6] = grid19;
		array24[7] = videoPage;
		object service23;
		xamlServiceProvider23.Add(typeFromHandle45, service23 = new SimpleValueTargetProvider(array24, Picker.TitleColorProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider23.Add(typeof(IReferenceProvider), service23);
		Type? typeFromHandle46 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver23 = new XmlNamespaceResolver();
		xmlNamespaceResolver23.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver23.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver23.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider23.Add(typeFromHandle46, new XamlTypeResolver(xmlNamespaceResolver23, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider23.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(125, 57)));
		object obj23 = ((IMarkupExtension)staticResourceExtension20).ProvideValue((IServiceProvider)xamlServiceProvider23);
		picker.SetValue(Picker.TitleColorProperty, (obj23 == null || !typeof(BindingBase).IsAssignableFrom(obj23.GetType())) ? obj23 : obj23);
		picker.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Fill);
		grid2.Children.Add(picker);
		verticalStackLayout5.Children.Add(grid2);
		grid3.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid3.SetValue(Grid.ColumnSpacingProperty, 10.0);
		label9.SetValue(Label.TextProperty, "质量档");
		staticResourceExtension21.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider24 = new XamlServiceProvider();
		Type? typeFromHandle47 = typeof(IProvideValueTarget);
		object[] array25 = new object[0 + 8];
		array25[0] = label9;
		array25[1] = grid3;
		array25[2] = verticalStackLayout5;
		array25[3] = border4;
		array25[4] = verticalStackLayout10;
		array25[5] = scrollView2;
		array25[6] = grid19;
		array25[7] = videoPage;
		object service24;
		xamlServiceProvider24.Add(typeFromHandle47, service24 = new SimpleValueTargetProvider(array25, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider24.Add(typeof(IReferenceProvider), service24);
		Type? typeFromHandle48 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver24 = new XmlNamespaceResolver();
		xmlNamespaceResolver24.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver24.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver24.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider24.Add(typeFromHandle48, new XamlTypeResolver(xmlNamespaceResolver24, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider24.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(129, 72)));
		object obj24 = ((IMarkupExtension)staticResourceExtension21).ProvideValue((IServiceProvider)xamlServiceProvider24);
		label9.SetValue(VisualElement.StyleProperty, (obj24 == null || !typeof(BindingBase).IsAssignableFrom(obj24.GetType())) ? obj24 : obj24);
		label9.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid3.Children.Add(label9);
		picker2.SetValue(Grid.ColumnProperty, 1);
		picker2.SetValue(Picker.FontSizeProperty, 13.0);
		picker2.SetDynamicResource(Picker.TextColorProperty, "TextPrimary");
		staticResourceExtension22.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider25 = new XamlServiceProvider();
		Type? typeFromHandle49 = typeof(IProvideValueTarget);
		object[] array26 = new object[0 + 8];
		array26[0] = picker2;
		array26[1] = grid3;
		array26[2] = verticalStackLayout5;
		array26[3] = border4;
		array26[4] = verticalStackLayout10;
		array26[5] = scrollView2;
		array26[6] = grid19;
		array26[7] = videoPage;
		object service25;
		xamlServiceProvider25.Add(typeFromHandle49, service25 = new SimpleValueTargetProvider(array26, Picker.TitleColorProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider25.Add(typeof(IReferenceProvider), service25);
		Type? typeFromHandle50 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver25 = new XmlNamespaceResolver();
		xmlNamespaceResolver25.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver25.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver25.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider25.Add(typeFromHandle50, new XamlTypeResolver(xmlNamespaceResolver25, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider25.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(131, 57)));
		object obj25 = ((IMarkupExtension)staticResourceExtension22).ProvideValue((IServiceProvider)xamlServiceProvider25);
		picker2.SetValue(Picker.TitleColorProperty, (obj25 == null || !typeof(BindingBase).IsAssignableFrom(obj25.GetType())) ? obj25 : obj25);
		picker2.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Fill);
		grid3.Children.Add(picker2);
		verticalStackLayout5.Children.Add(grid3);
		grid4.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid4.SetValue(Grid.ColumnSpacingProperty, 10.0);
		label10.SetValue(Label.TextProperty, "补帧模型");
		staticResourceExtension23.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider26 = new XamlServiceProvider();
		Type? typeFromHandle51 = typeof(IProvideValueTarget);
		object[] array27 = new object[0 + 8];
		array27[0] = label10;
		array27[1] = grid4;
		array27[2] = verticalStackLayout5;
		array27[3] = border4;
		array27[4] = verticalStackLayout10;
		array27[5] = scrollView2;
		array27[6] = grid19;
		array27[7] = videoPage;
		object service26;
		xamlServiceProvider26.Add(typeFromHandle51, service26 = new SimpleValueTargetProvider(array27, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider26.Add(typeof(IReferenceProvider), service26);
		Type? typeFromHandle52 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver26 = new XmlNamespaceResolver();
		xmlNamespaceResolver26.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver26.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver26.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider26.Add(typeFromHandle52, new XamlTypeResolver(xmlNamespaceResolver26, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider26.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(135, 48)));
		object obj26 = ((IMarkupExtension)staticResourceExtension23).ProvideValue((IServiceProvider)xamlServiceProvider26);
		label10.SetValue(VisualElement.StyleProperty, (obj26 == null || !typeof(BindingBase).IsAssignableFrom(obj26.GetType())) ? obj26 : obj26);
		label10.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid4.Children.Add(label10);
		pillGroup4.SetValue(Grid.ColumnProperty, 1);
		grid4.Children.Add(pillGroup4);
		verticalStackLayout5.Children.Add(grid4);
		grid5.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
		grid5.SetValue(Grid.ColumnSpacingProperty, 8.0);
		label11.SetValue(Label.TextProperty, "转场判定");
		label11.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension24.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider27 = new XamlServiceProvider();
		Type? typeFromHandle53 = typeof(IProvideValueTarget);
		object[] array28 = new object[0 + 8];
		array28[0] = label11;
		array28[1] = grid5;
		array28[2] = verticalStackLayout5;
		array28[3] = border4;
		array28[4] = verticalStackLayout10;
		array28[5] = scrollView2;
		array28[6] = grid19;
		array28[7] = videoPage;
		object service27;
		xamlServiceProvider27.Add(typeFromHandle53, service27 = new SimpleValueTargetProvider(array28, Label.TextColorProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider27.Add(typeof(IReferenceProvider), service27);
		Type? typeFromHandle54 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver27 = new XmlNamespaceResolver();
		xmlNamespaceResolver27.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver27.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver27.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider27.Add(typeFromHandle54, new XamlTypeResolver(xmlNamespaceResolver27, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider27.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(141, 62)));
		object obj27 = ((IMarkupExtension)staticResourceExtension24).ProvideValue((IServiceProvider)xamlServiceProvider27);
		label11.SetValue(Label.TextColorProperty, (obj27 == null || !typeof(BindingBase).IsAssignableFrom(obj27.GetType())) ? obj27 : obj27);
		label11.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		grid5.Children.Add(label11);
		sceneCutSwitch.SetValue(Switch.IsToggledProperty, true);
		sceneCutSwitch.SetValue(Grid.ColumnProperty, 1);
		sceneCutSwitch.SetValue(VisualElement.MinimumHeightRequestProperty, MinRowHeight);
		sceneCutSwitch.SetValue(VisualElement.HeightRequestProperty, MinRowHeight);
		sceneCutSwitch.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		sceneCutSwitch.SetValue(View.HorizontalOptionsProperty, LayoutOptions.End);
		grid5.Children.Add(sceneCutSwitch);
		verticalStackLayout5.Children.Add(grid5);
		slideRow.Title = "判定阈值";
		slideRow.Minimum = 20.0;
		slideRow.Maximum = 80.0;
		slideRow.Value = 40.0;
		verticalStackLayout5.Children.Add(slideRow);
		border4.SetValue(Border.ContentProperty, verticalStackLayout5);
		// 补帧页:挂「补帧」参数卡。
		if (IsInterpPage)
		{
			verticalStackLayout10.Children.Add(border4);
		}
		staticResourceExtension25.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider28 = new XamlServiceProvider();
		Type? typeFromHandle55 = typeof(IProvideValueTarget);
		object[] array29 = new object[0 + 5];
		array29[0] = border5;
		array29[1] = verticalStackLayout10;
		array29[2] = scrollView2;
		array29[3] = grid19;
		array29[4] = videoPage;
		object service28;
		xamlServiceProvider28.Add(typeFromHandle55, service28 = new SimpleValueTargetProvider(array29, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider28.Add(typeof(IReferenceProvider), service28);
		Type? typeFromHandle56 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver28 = new XmlNamespaceResolver();
		xmlNamespaceResolver28.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver28.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver28.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider28.Add(typeFromHandle56, new XamlTypeResolver(xmlNamespaceResolver28, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider28.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(152, 44)));
		object obj28 = ((IMarkupExtension)staticResourceExtension25).ProvideValue((IServiceProvider)xamlServiceProvider28);
		border5.SetValue(Border.StrokeProperty, (obj28 == null || !typeof(BindingBase).IsAssignableFrom(obj28.GetType())) ? obj28 : obj28);
		staticResourceExtension26.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider29 = new XamlServiceProvider();
		Type? typeFromHandle57 = typeof(IProvideValueTarget);
		object[] array30 = new object[0 + 5];
		array30[0] = border5;
		array30[1] = verticalStackLayout10;
		array30[2] = scrollView2;
		array30[3] = grid19;
		array30[4] = videoPage;
		object service29;
		xamlServiceProvider29.Add(typeFromHandle57, service29 = new SimpleValueTargetProvider(array30, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider29.Add(typeof(IReferenceProvider), service29);
		Type? typeFromHandle58 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver29 = new XmlNamespaceResolver();
		xmlNamespaceResolver29.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver29.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver29.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider29.Add(typeFromHandle58, new XamlTypeResolver(xmlNamespaceResolver29, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider29.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(152, 81)));
		object obj29 = ((IMarkupExtension)staticResourceExtension26).ProvideValue((IServiceProvider)xamlServiceProvider29);
		border5.SetValue(VisualElement.BackgroundColorProperty, (obj29 == null || !typeof(BindingBase).IsAssignableFrom(obj29.GetType())) ? obj29 : obj29);
		border5.SetValue(Border.StrokeThicknessProperty, 1.0);
		border5.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border5.SetValue(Border.PaddingProperty, new Thickness(16.0));
		verticalStackLayout8.SetValue(StackBase.SpacingProperty, 4.0);
		label12.SetValue(Label.TextProperty, "去除重复帧");
		label12.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension27.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider30 = new XamlServiceProvider();
		Type? typeFromHandle59 = typeof(IProvideValueTarget);
		object[] array31 = new object[0 + 7];
		array31[0] = label12;
		array31[1] = verticalStackLayout8;
		array31[2] = border5;
		array31[3] = verticalStackLayout10;
		array31[4] = scrollView2;
		array31[5] = grid19;
		array31[6] = videoPage;
		object service30;
		xamlServiceProvider30.Add(typeFromHandle59, service30 = new SimpleValueTargetProvider(array31, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider30.Add(typeof(IReferenceProvider), service30);
		Type? typeFromHandle60 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver30 = new XmlNamespaceResolver();
		xmlNamespaceResolver30.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver30.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver30.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider30.Add(typeFromHandle60, new XamlTypeResolver(xmlNamespaceResolver30, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider30.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(155, 56)));
		object obj30 = ((IMarkupExtension)staticResourceExtension27).ProvideValue((IServiceProvider)xamlServiceProvider30);
		label12.SetValue(Label.TextColorProperty, (obj30 == null || !typeof(BindingBase).IsAssignableFrom(obj30.GetType())) ? obj30 : obj30);
		verticalStackLayout8.Children.Add(label12);
		verticalStackLayout8.Children.Add(pillGroup5);
		label13.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label13.SetValue(Label.TextProperty, "需先开启补帧:删掉的帧要靠补帧补回,否则成片会变短。");
		label13.SetValue(Label.FontSizeProperty, 10.0);
		staticResourceExtension28.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider31 = new XamlServiceProvider();
		Type? typeFromHandle61 = typeof(IProvideValueTarget);
		object[] array32 = new object[0 + 7];
		array32[0] = label13;
		array32[1] = verticalStackLayout8;
		array32[2] = border5;
		array32[3] = verticalStackLayout10;
		array32[4] = scrollView2;
		array32[5] = grid19;
		array32[6] = videoPage;
		object service31;
		xamlServiceProvider31.Add(typeFromHandle61, service31 = new SimpleValueTargetProvider(array32, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider31.Add(typeof(IReferenceProvider), service31);
		Type? typeFromHandle62 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver31 = new XmlNamespaceResolver();
		xmlNamespaceResolver31.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver31.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver31.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider31.Add(typeFromHandle62, new XamlTypeResolver(xmlNamespaceResolver31, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider31.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(159, 46)));
		object obj31 = ((IMarkupExtension)staticResourceExtension28).ProvideValue((IServiceProvider)xamlServiceProvider31);
		label13.SetValue(Label.TextColorProperty, (obj31 == null || !typeof(BindingBase).IsAssignableFrom(obj31.GetType())) ? obj31 : obj31);
		label13.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		verticalStackLayout8.Children.Add(label13);
		grid6.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid6.SetValue(Grid.ColumnSpacingProperty, 10.0);
		grid6.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label14.SetValue(Label.TextProperty, "检测模式");
		staticResourceExtension29.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider32 = new XamlServiceProvider();
		Type? typeFromHandle63 = typeof(IProvideValueTarget);
		object[] array33 = new object[0 + 8];
		array33[0] = label14;
		array33[1] = grid6;
		array33[2] = verticalStackLayout8;
		array33[3] = border5;
		array33[4] = verticalStackLayout10;
		array33[5] = scrollView2;
		array33[6] = grid19;
		array33[7] = videoPage;
		object service32;
		xamlServiceProvider32.Add(typeFromHandle63, service32 = new SimpleValueTargetProvider(array33, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider32.Add(typeof(IReferenceProvider), service32);
		Type? typeFromHandle64 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver32 = new XmlNamespaceResolver();
		xmlNamespaceResolver32.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver32.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver32.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider32.Add(typeFromHandle64, new XamlTypeResolver(xmlNamespaceResolver32, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider32.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(162, 48)));
		object obj32 = ((IMarkupExtension)staticResourceExtension29).ProvideValue((IServiceProvider)xamlServiceProvider32);
		label14.SetValue(VisualElement.StyleProperty, (obj32 == null || !typeof(BindingBase).IsAssignableFrom(obj32.GetType())) ? obj32 : obj32);
		label14.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid6.Children.Add(label14);
		pillGroup6.SetValue(Grid.ColumnProperty, 1);
		grid6.Children.Add(pillGroup6);
		verticalStackLayout8.Children.Add(grid6);
		grid7.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid7.SetValue(Grid.ColumnSpacingProperty, 10.0);
		grid7.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label15.SetValue(Label.TextProperty, "智能策略");
		staticResourceExtension30.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider33 = new XamlServiceProvider();
		Type? typeFromHandle65 = typeof(IProvideValueTarget);
		object[] array34 = new object[0 + 8];
		array34[0] = label15;
		array34[1] = grid7;
		array34[2] = verticalStackLayout8;
		array34[3] = border5;
		array34[4] = verticalStackLayout10;
		array34[5] = scrollView2;
		array34[6] = grid19;
		array34[7] = videoPage;
		object service33;
		xamlServiceProvider33.Add(typeFromHandle65, service33 = new SimpleValueTargetProvider(array34, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider33.Add(typeof(IReferenceProvider), service33);
		Type? typeFromHandle66 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver33 = new XmlNamespaceResolver();
		xmlNamespaceResolver33.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver33.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver33.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider33.Add(typeFromHandle66, new XamlTypeResolver(xmlNamespaceResolver33, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider33.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(167, 48)));
		object obj33 = ((IMarkupExtension)staticResourceExtension30).ProvideValue((IServiceProvider)xamlServiceProvider33);
		label15.SetValue(VisualElement.StyleProperty, (obj33 == null || !typeof(BindingBase).IsAssignableFrom(obj33.GetType())) ? obj33 : obj33);
		label15.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid7.Children.Add(label15);
		pillGroup7.SetValue(Grid.ColumnProperty, 1);
		grid7.Children.Add(pillGroup7);
		verticalStackLayout8.Children.Add(grid7);
		grid8.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid8.SetValue(Grid.ColumnSpacingProperty, 10.0);
		grid8.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label16.SetValue(Label.TextProperty, "动画档位");
		staticResourceExtension31.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider34 = new XamlServiceProvider();
		Type? typeFromHandle67 = typeof(IProvideValueTarget);
		object[] array35 = new object[0 + 8];
		array35[0] = label16;
		array35[1] = grid8;
		array35[2] = verticalStackLayout8;
		array35[3] = border5;
		array35[4] = verticalStackLayout10;
		array35[5] = scrollView2;
		array35[6] = grid19;
		array35[7] = videoPage;
		object service34;
		xamlServiceProvider34.Add(typeFromHandle67, service34 = new SimpleValueTargetProvider(array35, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider34.Add(typeof(IReferenceProvider), service34);
		Type? typeFromHandle68 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver34 = new XmlNamespaceResolver();
		xmlNamespaceResolver34.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver34.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver34.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider34.Add(typeFromHandle68, new XamlTypeResolver(xmlNamespaceResolver34, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider34.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(172, 48)));
		object obj34 = ((IMarkupExtension)staticResourceExtension31).ProvideValue((IServiceProvider)xamlServiceProvider34);
		label16.SetValue(VisualElement.StyleProperty, (obj34 == null || !typeof(BindingBase).IsAssignableFrom(obj34.GetType())) ? obj34 : obj34);
		label16.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid8.Children.Add(label16);
		pillGroup8.SetValue(Grid.ColumnProperty, 1);
		grid8.Children.Add(pillGroup8);
		verticalStackLayout8.Children.Add(grid8);
		label17.SetValue(Label.TextProperty, "");
		label17.SetValue(Label.FontSizeProperty, 10.0);
		staticResourceExtension32.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider35 = new XamlServiceProvider();
		Type? typeFromHandle69 = typeof(IProvideValueTarget);
		object[] array36 = new object[0 + 7];
		array36[0] = label17;
		array36[1] = verticalStackLayout8;
		array36[2] = border5;
		array36[3] = verticalStackLayout10;
		array36[4] = scrollView2;
		array36[5] = grid19;
		array36[6] = videoPage;
		object service35;
		xamlServiceProvider35.Add(typeFromHandle69, service35 = new SimpleValueTargetProvider(array36, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider35.Add(typeof(IReferenceProvider), service35);
		Type? typeFromHandle70 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver35 = new XmlNamespaceResolver();
		xmlNamespaceResolver35.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver35.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver35.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider35.Add(typeFromHandle70, new XamlTypeResolver(xmlNamespaceResolver35, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider35.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(175, 77)));
		object obj35 = ((IMarkupExtension)staticResourceExtension32).ProvideValue((IServiceProvider)xamlServiceProvider35);
		label17.SetValue(Label.TextColorProperty, (obj35 == null || !typeof(BindingBase).IsAssignableFrom(obj35.GetType())) ? obj35 : obj35);
		label17.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		label17.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		verticalStackLayout8.Children.Add(label17);
		grid9.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid9.SetValue(Grid.ColumnSpacingProperty, 10.0);
		grid9.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label18.SetValue(Label.TextProperty, "去重算法");
		staticResourceExtension33.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider36 = new XamlServiceProvider();
		Type? typeFromHandle71 = typeof(IProvideValueTarget);
		object[] array37 = new object[0 + 8];
		array37[0] = label18;
		array37[1] = grid9;
		array37[2] = verticalStackLayout8;
		array37[3] = border5;
		array37[4] = verticalStackLayout10;
		array37[5] = scrollView2;
		array37[6] = grid19;
		array37[7] = videoPage;
		object service36;
		xamlServiceProvider36.Add(typeFromHandle71, service36 = new SimpleValueTargetProvider(array37, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider36.Add(typeof(IReferenceProvider), service36);
		Type? typeFromHandle72 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver36 = new XmlNamespaceResolver();
		xmlNamespaceResolver36.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver36.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver36.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider36.Add(typeFromHandle72, new XamlTypeResolver(xmlNamespaceResolver36, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider36.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(181, 48)));
		object obj36 = ((IMarkupExtension)staticResourceExtension33).ProvideValue((IServiceProvider)xamlServiceProvider36);
		label18.SetValue(VisualElement.StyleProperty, (obj36 == null || !typeof(BindingBase).IsAssignableFrom(obj36.GetType())) ? obj36 : obj36);
		label18.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid9.Children.Add(label18);
		pillGroup9.SetValue(Grid.ColumnProperty, 1);
		grid9.Children.Add(pillGroup9);
		verticalStackLayout8.Children.Add(grid9);
		verticalStackLayout6.SetValue(StackBase.SpacingProperty, 4.0);
		verticalStackLayout6.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		grid10.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid10.SetValue(Grid.ColumnSpacingProperty, 10.0);
		label19.SetValue(Label.TextProperty, "内容帧率");
		staticResourceExtension34.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider37 = new XamlServiceProvider();
		Type? typeFromHandle73 = typeof(IProvideValueTarget);
		object[] array38 = new object[0 + 9];
		array38[0] = label19;
		array38[1] = grid10;
		array38[2] = verticalStackLayout6;
		array38[3] = verticalStackLayout8;
		array38[4] = border5;
		array38[5] = verticalStackLayout10;
		array38[6] = scrollView2;
		array38[7] = grid19;
		array38[8] = videoPage;
		object service37;
		xamlServiceProvider37.Add(typeFromHandle73, service37 = new SimpleValueTargetProvider(array38, VisualElement.StyleProperty, new NameScope[10] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider37.Add(typeof(IReferenceProvider), service37);
		Type? typeFromHandle74 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver37 = new XmlNamespaceResolver();
		xmlNamespaceResolver37.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver37.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver37.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider37.Add(typeFromHandle74, new XamlTypeResolver(xmlNamespaceResolver37, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider37.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(187, 52)));
		object obj37 = ((IMarkupExtension)staticResourceExtension34).ProvideValue((IServiceProvider)xamlServiceProvider37);
		label19.SetValue(VisualElement.StyleProperty, (obj37 == null || !typeof(BindingBase).IsAssignableFrom(obj37.GetType())) ? obj37 : obj37);
		label19.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid10.Children.Add(label19);
		pillGroup10.SetValue(Grid.ColumnProperty, 1);
		grid10.Children.Add(pillGroup10);
		verticalStackLayout6.Children.Add(grid10);
		grid11.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
		grid11.SetValue(Grid.ColumnSpacingProperty, 10.0);
		grid11.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label20.SetValue(Label.TextProperty, "自定义");
		staticResourceExtension35.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider38 = new XamlServiceProvider();
		Type? typeFromHandle75 = typeof(IProvideValueTarget);
		object[] array39 = new object[0 + 9];
		array39[0] = label20;
		array39[1] = grid11;
		array39[2] = verticalStackLayout6;
		array39[3] = verticalStackLayout8;
		array39[4] = border5;
		array39[5] = verticalStackLayout10;
		array39[6] = scrollView2;
		array39[7] = grid19;
		array39[8] = videoPage;
		object service38;
		xamlServiceProvider38.Add(typeFromHandle75, service38 = new SimpleValueTargetProvider(array39, VisualElement.StyleProperty, new NameScope[10] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider38.Add(typeof(IReferenceProvider), service38);
		Type? typeFromHandle76 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver38 = new XmlNamespaceResolver();
		xmlNamespaceResolver38.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver38.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver38.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider38.Add(typeFromHandle76, new XamlTypeResolver(xmlNamespaceResolver38, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider38.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(191, 51)));
		object obj38 = ((IMarkupExtension)staticResourceExtension35).ProvideValue((IServiceProvider)xamlServiceProvider38);
		label20.SetValue(VisualElement.StyleProperty, (obj38 == null || !typeof(BindingBase).IsAssignableFrom(obj38.GetType())) ? obj38 : obj38);
		label20.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid11.Children.Add(label20);
		entry.SetValue(Grid.ColumnProperty, 1);
		entry.SetValue(Entry.KeyboardProperty, new KeyboardTypeConverter().ConvertFromInvariantString("Numeric"));
		entry.SetValue(Entry.TextProperty, "8");
		entry.SetDynamicResource(Entry.TextColorProperty, "TextPrimary");
		staticResourceExtension36.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider39 = new XamlServiceProvider();
		Type? typeFromHandle77 = typeof(IProvideValueTarget);
		object[] array40 = new object[0 + 9];
		array40[0] = entry;
		array40[1] = grid11;
		array40[2] = verticalStackLayout6;
		array40[3] = verticalStackLayout8;
		array40[4] = border5;
		array40[5] = verticalStackLayout10;
		array40[6] = scrollView2;
		array40[7] = grid19;
		array40[8] = videoPage;
		object service39;
		xamlServiceProvider39.Add(typeFromHandle77, service39 = new SimpleValueTargetProvider(array40, VisualElement.BackgroundColorProperty, new NameScope[10] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider39.Add(typeof(IReferenceProvider), service39);
		Type? typeFromHandle78 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver39 = new XmlNamespaceResolver();
		xmlNamespaceResolver39.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver39.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver39.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider39.Add(typeFromHandle78, new XamlTypeResolver(xmlNamespaceResolver39, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider39.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(193, 58)));
		object obj39 = ((IMarkupExtension)staticResourceExtension36).ProvideValue((IServiceProvider)xamlServiceProvider39);
		entry.SetValue(VisualElement.BackgroundColorProperty, (obj39 == null || !typeof(BindingBase).IsAssignableFrom(obj39.GetType())) ? obj39 : obj39);
		entry.SetValue(Entry.PlaceholderProperty, "8/12/24");
		entry.SetValue(VisualElement.HeightRequestProperty, 36.0);
		grid11.Children.Add(entry);
		verticalStackLayout6.Children.Add(grid11);
		verticalStackLayout8.Children.Add(verticalStackLayout6);
		verticalStackLayout7.SetValue(StackBase.SpacingProperty, 1.0);
		verticalStackLayout7.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		slideRow2.Title = "差异快筛";
		slideRow2.Minimum = 0.5;
		slideRow2.Maximum = 10.0;
		slideRow2.Value = 3.0;
		slideRow2.Decimals = 1;
		verticalStackLayout7.Children.Add(slideRow2);
		slideRow3.Title = "相似度阈值";
		slideRow3.Minimum = 0.9;
		slideRow3.Maximum = 0.999;
		slideRow3.Value = 0.97;
		slideRow3.Decimals = 3;
		verticalStackLayout7.Children.Add(slideRow3);
		verticalStackLayout8.Children.Add(verticalStackLayout7);
		border5.SetValue(Border.ContentProperty, verticalStackLayout8);
		// 补帧页:挂「去重」参数卡(去重必须配合补帧)。
		if (IsInterpPage)
		{
			verticalStackLayout10.Children.Add(border5);
		}
		staticResourceExtension37.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider40 = new XamlServiceProvider();
		Type? typeFromHandle79 = typeof(IProvideValueTarget);
		object[] array41 = new object[0 + 5];
		array41[0] = border6;
		array41[1] = verticalStackLayout10;
		array41[2] = scrollView2;
		array41[3] = grid19;
		array41[4] = videoPage;
		object service40;
		xamlServiceProvider40.Add(typeFromHandle79, service40 = new SimpleValueTargetProvider(array41, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider40.Add(typeof(IReferenceProvider), service40);
		Type? typeFromHandle80 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver40 = new XmlNamespaceResolver();
		xmlNamespaceResolver40.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver40.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver40.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider40.Add(typeFromHandle80, new XamlTypeResolver(xmlNamespaceResolver40, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider40.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(208, 25)));
		object obj40 = ((IMarkupExtension)staticResourceExtension37).ProvideValue((IServiceProvider)xamlServiceProvider40);
		border6.SetValue(Border.StrokeProperty, (obj40 == null || !typeof(BindingBase).IsAssignableFrom(obj40.GetType())) ? obj40 : obj40);
		staticResourceExtension38.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider41 = new XamlServiceProvider();
		Type? typeFromHandle81 = typeof(IProvideValueTarget);
		object[] array42 = new object[0 + 5];
		array42[0] = border6;
		array42[1] = verticalStackLayout10;
		array42[2] = scrollView2;
		array42[3] = grid19;
		array42[4] = videoPage;
		object service41;
		xamlServiceProvider41.Add(typeFromHandle81, service41 = new SimpleValueTargetProvider(array42, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider41.Add(typeof(IReferenceProvider), service41);
		Type? typeFromHandle82 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver41 = new XmlNamespaceResolver();
		xmlNamespaceResolver41.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver41.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver41.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider41.Add(typeFromHandle82, new XamlTypeResolver(xmlNamespaceResolver41, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider41.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(208, 62)));
		object obj41 = ((IMarkupExtension)staticResourceExtension38).ProvideValue((IServiceProvider)xamlServiceProvider41);
		border6.SetValue(VisualElement.BackgroundColorProperty, (obj41 == null || !typeof(BindingBase).IsAssignableFrom(obj41.GetType())) ? obj41 : obj41);
		border6.SetValue(Border.StrokeThicknessProperty, 1.0);
		border6.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border6.SetValue(Border.PaddingProperty, new Thickness(16.0));
		verticalStackLayout9.SetValue(StackBase.SpacingProperty, 4.0);
		label21.SetValue(Label.TextProperty, "导出");
		label21.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension39.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider42 = new XamlServiceProvider();
		Type? typeFromHandle83 = typeof(IProvideValueTarget);
		object[] array43 = new object[0 + 7];
		array43[0] = label21;
		array43[1] = verticalStackLayout9;
		array43[2] = border6;
		array43[3] = verticalStackLayout10;
		array43[4] = scrollView2;
		array43[5] = grid19;
		array43[6] = videoPage;
		object service42;
		xamlServiceProvider42.Add(typeFromHandle83, service42 = new SimpleValueTargetProvider(array43, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider42.Add(typeof(IReferenceProvider), service42);
		Type? typeFromHandle84 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver42 = new XmlNamespaceResolver();
		xmlNamespaceResolver42.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver42.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver42.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider42.Add(typeFromHandle84, new XamlTypeResolver(xmlNamespaceResolver42, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider42.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(211, 56)));
		object obj42 = ((IMarkupExtension)staticResourceExtension39).ProvideValue((IServiceProvider)xamlServiceProvider42);
		label21.SetValue(Label.TextColorProperty, (obj42 == null || !typeof(BindingBase).IsAssignableFrom(obj42.GetType())) ? obj42 : obj42);
		verticalStackLayout9.Children.Add(label21);
		grid12.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid12.SetValue(Grid.ColumnSpacingProperty, 10.0);
		label22.SetValue(Label.TextProperty, "VFR 支持");
		staticResourceExtension40.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider43 = new XamlServiceProvider();
		Type? typeFromHandle85 = typeof(IProvideValueTarget);
		object[] array44 = new object[0 + 8];
		array44[0] = label22;
		array44[1] = grid12;
		array44[2] = verticalStackLayout9;
		array44[3] = border6;
		array44[4] = verticalStackLayout10;
		array44[5] = scrollView2;
		array44[6] = grid19;
		array44[7] = videoPage;
		object service43;
		xamlServiceProvider43.Add(typeFromHandle85, service43 = new SimpleValueTargetProvider(array44, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider43.Add(typeof(IReferenceProvider), service43);
		Type? typeFromHandle86 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver43 = new XmlNamespaceResolver();
		xmlNamespaceResolver43.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver43.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver43.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider43.Add(typeFromHandle86, new XamlTypeResolver(xmlNamespaceResolver43, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider43.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(214, 50)));
		object obj43 = ((IMarkupExtension)staticResourceExtension40).ProvideValue((IServiceProvider)xamlServiceProvider43);
		label22.SetValue(VisualElement.StyleProperty, (obj43 == null || !typeof(BindingBase).IsAssignableFrom(obj43.GetType())) ? obj43 : obj43);
		label22.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid12.Children.Add(label22);
		pillGroup11.SetValue(Grid.ColumnProperty, 1);
		grid12.Children.Add(pillGroup11);
		verticalStackLayout9.Children.Add(grid12);
		grid13.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(new GridLength(70.0)), new ColumnDefinition(GridLength.Star)));
		grid13.SetValue(Grid.ColumnSpacingProperty, 10.0);
		label23.SetValue(Label.TextProperty, "导出格式");
		staticResourceExtension41.Key = "OptLabel";
		XamlServiceProvider xamlServiceProvider44 = new XamlServiceProvider();
		Type? typeFromHandle87 = typeof(IProvideValueTarget);
		object[] array45 = new object[0 + 8];
		array45[0] = label23;
		array45[1] = grid13;
		array45[2] = verticalStackLayout9;
		array45[3] = border6;
		array45[4] = verticalStackLayout10;
		array45[5] = scrollView2;
		array45[6] = grid19;
		array45[7] = videoPage;
		object service44;
		xamlServiceProvider44.Add(typeFromHandle87, service44 = new SimpleValueTargetProvider(array45, VisualElement.StyleProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider44.Add(typeof(IReferenceProvider), service44);
		Type? typeFromHandle88 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver44 = new XmlNamespaceResolver();
		xmlNamespaceResolver44.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver44.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver44.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider44.Add(typeFromHandle88, new XamlTypeResolver(xmlNamespaceResolver44, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider44.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(218, 48)));
		object obj44 = ((IMarkupExtension)staticResourceExtension41).ProvideValue((IServiceProvider)xamlServiceProvider44);
		label23.SetValue(VisualElement.StyleProperty, (obj44 == null || !typeof(BindingBase).IsAssignableFrom(obj44.GetType())) ? obj44 : obj44);
		label23.SetValue(VisualElement.WidthRequestProperty, 70.0);
		grid13.Children.Add(label23);
		pillGroup12.SetValue(Grid.ColumnProperty, 1);
		grid13.Children.Add(pillGroup12);
		verticalStackLayout9.Children.Add(grid13);
		grid14.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
		grid14.SetValue(Grid.ColumnSpacingProperty, 8.0);
		label24.SetValue(Label.TextProperty, "并行解码与编码");
		label24.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension42.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider45 = new XamlServiceProvider();
		Type? typeFromHandle89 = typeof(IProvideValueTarget);
		object[] array46 = new object[0 + 8];
		array46[0] = label24;
		array46[1] = grid14;
		array46[2] = verticalStackLayout9;
		array46[3] = border6;
		array46[4] = verticalStackLayout10;
		array46[5] = scrollView2;
		array46[6] = grid19;
		array46[7] = videoPage;
		object service45;
		xamlServiceProvider45.Add(typeFromHandle89, service45 = new SimpleValueTargetProvider(array46, Label.TextColorProperty, new NameScope[9] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider45.Add(typeof(IReferenceProvider), service45);
		Type? typeFromHandle90 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver45 = new XmlNamespaceResolver();
		xmlNamespaceResolver45.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver45.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver45.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider45.Add(typeFromHandle90, new XamlTypeResolver(xmlNamespaceResolver45, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider45.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(224, 65)));
		object obj45 = ((IMarkupExtension)staticResourceExtension42).ProvideValue((IServiceProvider)xamlServiceProvider45);
		label24.SetValue(Label.TextColorProperty, (obj45 == null || !typeof(BindingBase).IsAssignableFrom(obj45.GetType())) ? obj45 : obj45);
		label24.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		grid14.Children.Add(label24);
		aiMemPipeSwitch.SetValue(Grid.ColumnProperty, 1);
		aiMemPipeSwitch.SetValue(VisualElement.MinimumHeightRequestProperty, MinRowHeight);
		aiMemPipeSwitch.SetValue(VisualElement.HeightRequestProperty, MinRowHeight);
		aiMemPipeSwitch.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		aiMemPipeSwitch.SetValue(View.HorizontalOptionsProperty, LayoutOptions.End);
		grid14.Children.Add(aiMemPipeSwitch);
		verticalStackLayout9.Children.Add(grid14);
		// 「并行解码与编码」只对 ncnn 超分链路有效,补帧页不显示。
		grid14.IsVisible = !IsInterpPage;
		border6.SetValue(Border.ContentProperty, verticalStackLayout9);
		verticalStackLayout10.Children.Add(border6);
		border7.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		staticResourceExtension43.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider46 = new XamlServiceProvider();
		Type? typeFromHandle91 = typeof(IProvideValueTarget);
		object[] array47 = new object[0 + 5];
		array47[0] = border7;
		array47[1] = verticalStackLayout10;
		array47[2] = scrollView2;
		array47[3] = grid19;
		array47[4] = videoPage;
		object service46;
		xamlServiceProvider46.Add(typeFromHandle91, service46 = new SimpleValueTargetProvider(array47, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider46.Add(typeof(IReferenceProvider), service46);
		Type? typeFromHandle92 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver46 = new XmlNamespaceResolver();
		xmlNamespaceResolver46.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver46.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver46.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider46.Add(typeFromHandle92, new XamlTypeResolver(xmlNamespaceResolver46, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider46.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(238, 25)));
		object obj46 = ((IMarkupExtension)staticResourceExtension43).ProvideValue((IServiceProvider)xamlServiceProvider46);
		border7.SetValue(Border.StrokeProperty, (obj46 == null || !typeof(BindingBase).IsAssignableFrom(obj46.GetType())) ? obj46 : obj46);
		staticResourceExtension44.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider47 = new XamlServiceProvider();
		Type? typeFromHandle93 = typeof(IProvideValueTarget);
		object[] array48 = new object[0 + 5];
		array48[0] = border7;
		array48[1] = verticalStackLayout10;
		array48[2] = scrollView2;
		array48[3] = grid19;
		array48[4] = videoPage;
		object service47;
		xamlServiceProvider47.Add(typeFromHandle93, service47 = new SimpleValueTargetProvider(array48, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider47.Add(typeof(IReferenceProvider), service47);
		Type? typeFromHandle94 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver47 = new XmlNamespaceResolver();
		xmlNamespaceResolver47.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver47.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver47.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider47.Add(typeFromHandle94, new XamlTypeResolver(xmlNamespaceResolver47, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider47.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(238, 62)));
		object obj47 = ((IMarkupExtension)staticResourceExtension44).ProvideValue((IServiceProvider)xamlServiceProvider47);
		border7.SetValue(VisualElement.BackgroundColorProperty, (obj47 == null || !typeof(BindingBase).IsAssignableFrom(obj47.GetType())) ? obj47 : obj47);
		border7.SetValue(Border.StrokeThicknessProperty, 1.0);
		border7.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border7.SetValue(Border.PaddingProperty, new Thickness(16.0));
		scrollView.SetValue(VisualElement.HeightRequestProperty, 104.0);
		scrollView.SetValue(ScrollView.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Never);
		label25.SetValue(Label.TextProperty, "");
		label25.SetValue(Label.FontSizeProperty, 10.0);
		staticResourceExtension45.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider48 = new XamlServiceProvider();
		Type? typeFromHandle95 = typeof(IProvideValueTarget);
		object[] array49 = new object[0 + 7];
		array49[0] = label25;
		array49[1] = scrollView;
		array49[2] = border7;
		array49[3] = verticalStackLayout10;
		array49[4] = scrollView2;
		array49[5] = grid19;
		array49[6] = videoPage;
		object service48;
		xamlServiceProvider48.Add(typeFromHandle95, service48 = new SimpleValueTargetProvider(array49, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider48.Add(typeof(IReferenceProvider), service48);
		Type? typeFromHandle96 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver48 = new XmlNamespaceResolver();
		xmlNamespaceResolver48.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver48.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver48.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider48.Add(typeFromHandle96, new XamlTypeResolver(xmlNamespaceResolver48, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider48.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(242, 72)));
		object obj48 = ((IMarkupExtension)staticResourceExtension45).ProvideValue((IServiceProvider)xamlServiceProvider48);
		label25.SetValue(Label.TextColorProperty, (obj48 == null || !typeof(BindingBase).IsAssignableFrom(obj48.GetType())) ? obj48 : obj48);
		label25.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		label25.SetValue(Label.FontFamilyProperty, "monospace");
		scrollView.Content = label25;
		border7.SetValue(Border.ContentProperty, scrollView);
		verticalStackLayout10.Children.Add(border7);
		boxView.SetValue(VisualElement.HeightRequestProperty, 28.0);
		boxView.SetValue(BoxView.ColorProperty, Colors.Transparent);
		verticalStackLayout10.Children.Add(boxView);
		scrollView2.Content = verticalStackLayout10;
		grid19.Children.Add(scrollView2);
		verticalStackLayout11.SetValue(Grid.RowProperty, 3);
		verticalStackLayout11.SetValue(StackBase.SpacingProperty, 6.0);
		button2.SetValue(Button.TextProperty, IsInterpPage ? "开始补帧" : "开始超分");
		button2.SetValue(VisualElement.IsEnabledProperty, false);
		staticResourceExtension46.Key = "CardBtn";
		XamlServiceProvider xamlServiceProvider49 = new XamlServiceProvider();
		Type? typeFromHandle97 = typeof(IProvideValueTarget);
		object[] array50 = new object[0 + 4];
		array50[0] = button2;
		array50[1] = verticalStackLayout11;
		array50[2] = grid19;
		array50[3] = videoPage;
		object service49;
		xamlServiceProvider49.Add(typeFromHandle97, service49 = new SimpleValueTargetProvider(array50, VisualElement.StyleProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider49.Add(typeof(IReferenceProvider), service49);
		Type? typeFromHandle98 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver49 = new XmlNamespaceResolver();
		xmlNamespaceResolver49.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver49.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver49.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider49.Add(typeFromHandle98, new XamlTypeResolver(xmlNamespaceResolver49, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider49.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(254, 21)));
		object obj49 = ((IMarkupExtension)staticResourceExtension46).ProvideValue((IServiceProvider)xamlServiceProvider49);
		button2.SetValue(VisualElement.StyleProperty, (obj49 == null || !typeof(BindingBase).IsAssignableFrom(obj49.GetType())) ? obj49 : obj49);
		button2.Clicked += videoPage.RunBtn_Clicked;
		verticalStackLayout11.Children.Add(button2);
		label26.SetValue(Label.TextProperty, "处理中:上方参数已锁定,本次不响应调整;停止后可修改");
		label26.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label26.SetValue(Label.FontSizeProperty, 10.0);
		staticResourceExtension47.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider50 = new XamlServiceProvider();
		Type? typeFromHandle99 = typeof(IProvideValueTarget);
		object[] array51 = new object[0 + 4];
		array51[0] = label26;
		array51[1] = verticalStackLayout11;
		array51[2] = grid19;
		array51[3] = videoPage;
		object service50;
		xamlServiceProvider50.Add(typeFromHandle99, service50 = new SimpleValueTargetProvider(array51, Label.TextColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider50.Add(typeof(IReferenceProvider), service50);
		Type? typeFromHandle100 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver50 = new XmlNamespaceResolver();
		xmlNamespaceResolver50.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver50.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver50.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider50.Add(typeFromHandle100, new XamlTypeResolver(xmlNamespaceResolver50, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider50.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(256, 34)));
		object obj50 = ((IMarkupExtension)staticResourceExtension47).ProvideValue((IServiceProvider)xamlServiceProvider50);
		label26.SetValue(Label.TextColorProperty, (obj50 == null || !typeof(BindingBase).IsAssignableFrom(obj50.GetType())) ? obj50 : obj50);
		label26.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		label26.SetValue(Label.HorizontalTextAlignmentProperty, TextAlignment.Center);
		verticalStackLayout11.Children.Add(label26);
		grid19.Children.Add(verticalStackLayout11);
		verticalStackLayout12.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		verticalStackLayout12.SetValue(Grid.RowProperty, 4);
		verticalStackLayout12.SetValue(StackBase.SpacingProperty, 6.0);
		progressBar.SetValue(ProgressBar.ProgressProperty, 0.0);
		staticResourceExtension48.Key = "Primary";
		XamlServiceProvider xamlServiceProvider51 = new XamlServiceProvider();
		Type? typeFromHandle101 = typeof(IProvideValueTarget);
		object[] array52 = new object[0 + 4];
		array52[0] = progressBar;
		array52[1] = verticalStackLayout12;
		array52[2] = grid19;
		array52[3] = videoPage;
		object service51;
		xamlServiceProvider51.Add(typeFromHandle101, service51 = new SimpleValueTargetProvider(array52, ProgressBar.ProgressColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider51.Add(typeof(IReferenceProvider), service51);
		Type? typeFromHandle102 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver51 = new XmlNamespaceResolver();
		xmlNamespaceResolver51.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver51.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver51.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider51.Add(typeFromHandle102, new XamlTypeResolver(xmlNamespaceResolver51, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider51.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(264, 56)));
		object obj51 = ((IMarkupExtension)staticResourceExtension48).ProvideValue((IServiceProvider)xamlServiceProvider51);
		progressBar.SetValue(ProgressBar.ProgressColorProperty, (obj51 == null || !typeof(BindingBase).IsAssignableFrom(obj51.GetType())) ? obj51 : obj51);
		staticResourceExtension49.Key = "Gray900";
		XamlServiceProvider xamlServiceProvider52 = new XamlServiceProvider();
		Type? typeFromHandle103 = typeof(IProvideValueTarget);
		object[] array53 = new object[0 + 4];
		array53[0] = progressBar;
		array53[1] = verticalStackLayout12;
		array53[2] = grid19;
		array53[3] = videoPage;
		object service52;
		xamlServiceProvider52.Add(typeFromHandle103, service52 = new SimpleValueTargetProvider(array53, VisualElement.BackgroundColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider52.Add(typeof(IReferenceProvider), service52);
		Type? typeFromHandle104 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver52 = new XmlNamespaceResolver();
		xmlNamespaceResolver52.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver52.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver52.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider52.Add(typeFromHandle104, new XamlTypeResolver(xmlNamespaceResolver52, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider52.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(265, 26)));
		object obj52 = ((IMarkupExtension)staticResourceExtension49).ProvideValue((IServiceProvider)xamlServiceProvider52);
		progressBar.SetValue(VisualElement.BackgroundColorProperty, (obj52 == null || !typeof(BindingBase).IsAssignableFrom(obj52.GetType())) ? obj52 : obj52);
		progressBar.SetValue(VisualElement.HeightRequestProperty, 6.0);
		verticalStackLayout12.Children.Add(progressBar);
		label27.SetValue(Label.TextProperty, "");
		label27.SetValue(Label.FontSizeProperty, 12.0);
		staticResourceExtension50.Key = "Gray300";
		XamlServiceProvider xamlServiceProvider53 = new XamlServiceProvider();
		Type? typeFromHandle105 = typeof(IProvideValueTarget);
		object[] array54 = new object[0 + 4];
		array54[0] = label27;
		array54[1] = verticalStackLayout12;
		array54[2] = grid19;
		array54[3] = videoPage;
		object service53;
		xamlServiceProvider53.Add(typeFromHandle105, service53 = new SimpleValueTargetProvider(array54, Label.TextColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider53.Add(typeof(IReferenceProvider), service53);
		Type? typeFromHandle106 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver53 = new XmlNamespaceResolver();
		xmlNamespaceResolver53.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver53.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver53.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider53.Add(typeFromHandle106, new XamlTypeResolver(xmlNamespaceResolver53, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider53.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(266, 58)));
		object obj53 = ((IMarkupExtension)staticResourceExtension50).ProvideValue((IServiceProvider)xamlServiceProvider53);
		label27.SetValue(Label.TextColorProperty, (obj53 == null || !typeof(BindingBase).IsAssignableFrom(obj53.GetType())) ? obj53 : obj53);
		label27.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		verticalStackLayout12.Children.Add(label27);
		grid19.Children.Add(verticalStackLayout12);
		grid15.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		grid15.SetValue(Grid.RowProperty, 5);
		grid15.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)));
		grid15.SetValue(Grid.ColumnSpacingProperty, 10.0);
		grid15.SetValue(View.MarginProperty, new Thickness(0.0, 0.0, 0.0, 16.0));
		button3.SetValue(Button.TextProperty, "暂停");
		staticResourceExtension51.Key = "GhostBtn";
		XamlServiceProvider xamlServiceProvider54 = new XamlServiceProvider();
		Type? typeFromHandle107 = typeof(IProvideValueTarget);
		object[] array55 = new object[0 + 4];
		array55[0] = button3;
		array55[1] = grid15;
		array55[2] = grid19;
		array55[3] = videoPage;
		object service54;
		xamlServiceProvider54.Add(typeFromHandle107, service54 = new SimpleValueTargetProvider(array55, VisualElement.StyleProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider54.Add(typeof(IReferenceProvider), service54);
		Type? typeFromHandle108 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver54 = new XmlNamespaceResolver();
		xmlNamespaceResolver54.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver54.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver54.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider54.Add(typeFromHandle108, new XamlTypeResolver(xmlNamespaceResolver54, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider54.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(276, 49)));
		object obj54 = ((IMarkupExtension)staticResourceExtension51).ProvideValue((IServiceProvider)xamlServiceProvider54);
		button3.SetValue(VisualElement.StyleProperty, (obj54 == null || !typeof(BindingBase).IsAssignableFrom(obj54.GetType())) ? obj54 : obj54);
		button3.SetValue(VisualElement.HeightRequestProperty, 46.0);
		button3.Clicked += videoPage.PauseBtn_Clicked;
		grid15.Children.Add(button3);
		button4.SetValue(Button.TextProperty, "停止");
		button4.SetValue(Grid.ColumnProperty, 1);
		staticResourceExtension52.Key = "DangerBtn";
		XamlServiceProvider xamlServiceProvider55 = new XamlServiceProvider();
		Type? typeFromHandle109 = typeof(IProvideValueTarget);
		object[] array56 = new object[0 + 4];
		array56[0] = button4;
		array56[1] = grid15;
		array56[2] = grid19;
		array56[3] = videoPage;
		object service55;
		xamlServiceProvider55.Add(typeFromHandle109, service55 = new SimpleValueTargetProvider(array56, VisualElement.StyleProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider55.Add(typeof(IReferenceProvider), service55);
		Type? typeFromHandle110 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver55 = new XmlNamespaceResolver();
		xmlNamespaceResolver55.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver55.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver55.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider55.Add(typeFromHandle110, new XamlTypeResolver(xmlNamespaceResolver55, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider55.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(279, 21)));
		object obj55 = ((IMarkupExtension)staticResourceExtension52).ProvideValue((IServiceProvider)xamlServiceProvider55);
		button4.SetValue(VisualElement.StyleProperty, (obj55 == null || !typeof(BindingBase).IsAssignableFrom(obj55.GetType())) ? obj55 : obj55);
		button4.SetValue(VisualElement.HeightRequestProperty, 46.0);
		button4.Clicked += videoPage.CancelBtn_Clicked;
		grid15.Children.Add(button4);
		grid19.Children.Add(grid15);
		grid17.SetValue(Grid.RowProperty, 0);
		grid17.SetValue(Grid.RowSpanProperty, 6);
		grid17.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		staticResourceExtension53.Key = "OverlayMask";
		XamlServiceProvider xamlServiceProvider56 = new XamlServiceProvider();
		Type? typeFromHandle111 = typeof(IProvideValueTarget);
		object[] array57 = new object[0 + 3];
		array57[0] = grid17;
		array57[1] = grid19;
		array57[2] = videoPage;
		object service56;
		xamlServiceProvider56.Add(typeFromHandle111, service56 = new SimpleValueTargetProvider(array57, VisualElement.BackgroundColorProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider56.Add(typeof(IReferenceProvider), service56);
		Type? typeFromHandle112 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver56 = new XmlNamespaceResolver();
		xmlNamespaceResolver56.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver56.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver56.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider56.Add(typeFromHandle112, new XamlTypeResolver(xmlNamespaceResolver56, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider56.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(286, 15)));
		object obj56 = ((IMarkupExtension)staticResourceExtension53).ProvideValue((IServiceProvider)xamlServiceProvider56);
		grid17.SetValue(VisualElement.BackgroundColorProperty, (obj56 == null || !typeof(BindingBase).IsAssignableFrom(obj56.GetType())) ? obj56 : obj56);
		tapGestureRecognizer2.Tapped += videoPage.StopOverlay_Tapped;
		grid17.GestureRecognizers.Add(tapGestureRecognizer2);
		staticResourceExtension54.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider57 = new XamlServiceProvider();
		Type? typeFromHandle113 = typeof(IProvideValueTarget);
		object[] array58 = new object[0 + 4];
		array58[0] = border8;
		array58[1] = grid17;
		array58[2] = grid19;
		array58[3] = videoPage;
		object service57;
		xamlServiceProvider57.Add(typeFromHandle113, service57 = new SimpleValueTargetProvider(array58, VisualElement.BackgroundColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider57.Add(typeof(IReferenceProvider), service57);
		Type? typeFromHandle114 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver57 = new XmlNamespaceResolver();
		xmlNamespaceResolver57.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver57.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver57.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider57.Add(typeFromHandle114, new XamlTypeResolver(xmlNamespaceResolver57, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider57.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(290, 21)));
		object obj57 = ((IMarkupExtension)staticResourceExtension54).ProvideValue((IServiceProvider)xamlServiceProvider57);
		border8.SetValue(VisualElement.BackgroundColorProperty, (obj57 == null || !typeof(BindingBase).IsAssignableFrom(obj57.GetType())) ? obj57 : obj57);
		staticResourceExtension55.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider58 = new XamlServiceProvider();
		Type? typeFromHandle115 = typeof(IProvideValueTarget);
		object[] array59 = new object[0 + 4];
		array59[0] = border8;
		array59[1] = grid17;
		array59[2] = grid19;
		array59[3] = videoPage;
		object service58;
		xamlServiceProvider58.Add(typeFromHandle115, service58 = new SimpleValueTargetProvider(array59, Border.StrokeProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider58.Add(typeof(IReferenceProvider), service58);
		Type? typeFromHandle116 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver58 = new XmlNamespaceResolver();
		xmlNamespaceResolver58.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver58.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver58.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider58.Add(typeFromHandle116, new XamlTypeResolver(xmlNamespaceResolver58, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider58.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(290, 63)));
		object obj58 = ((IMarkupExtension)staticResourceExtension55).ProvideValue((IServiceProvider)xamlServiceProvider58);
		border8.SetValue(Border.StrokeProperty, (obj58 == null || !typeof(BindingBase).IsAssignableFrom(obj58.GetType())) ? obj58 : obj58);
		border8.SetValue(Border.StrokeThicknessProperty, 1.0);
		border8.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border8.SetValue(Border.PaddingProperty, new Thickness(16.0, 16.0, 16.0, 16.0));
		border8.SetValue(View.MarginProperty, new Thickness(16.0, 16.0, 16.0, 16.0));
		border8.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		verticalStackLayout13.SetValue(StackBase.SpacingProperty, 12.0);
		label28.SetValue(Label.TextProperty, "真的要停止吗");
		DesignV2.BindText(label28, "TextPrimary");
		label28.SetValue(Label.FontSizeProperty, DesignV2.FontTitle);
		label28.SetValue(Label.FontAttributesProperty, FontAttributes.Bold);
		verticalStackLayout13.Children.Add(label28);
		label29.SetValue(Label.TextProperty, "将会停止处理,并清理这次产生的临时文件。已经做完的部分不会保留。");
		staticResourceExtension56.Key = "TextBody";
		XamlServiceProvider xamlServiceProvider59 = new XamlServiceProvider();
		Type? typeFromHandle117 = typeof(IProvideValueTarget);
		object[] array60 = new object[0 + 6];
		array60[0] = label29;
		array60[1] = verticalStackLayout13;
		array60[2] = border8;
		array60[3] = grid17;
		array60[4] = grid19;
		array60[5] = videoPage;
		object service59;
		xamlServiceProvider59.Add(typeFromHandle117, service59 = new SimpleValueTargetProvider(array60, Label.TextColorProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider59.Add(typeof(IReferenceProvider), service59);
		Type? typeFromHandle118 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver59 = new XmlNamespaceResolver();
		xmlNamespaceResolver59.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver59.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver59.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider59.Add(typeFromHandle118, new XamlTypeResolver(xmlNamespaceResolver59, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider59.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(296, 28)));
		object obj59 = ((IMarkupExtension)staticResourceExtension56).ProvideValue((IServiceProvider)xamlServiceProvider59);
		label29.SetValue(Label.TextColorProperty, (obj59 == null || !typeof(BindingBase).IsAssignableFrom(obj59.GetType())) ? obj59 : obj59);
		label29.SetValue(Label.FontSizeProperty, DesignV2.FontBody);
		label29.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		DesignV2.BindText(label29, "TextSecondary");
		verticalStackLayout13.Children.Add(label29);
		grid16.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)));
		grid16.SetValue(Grid.ColumnSpacingProperty, 10.0);
		button5.SetValue(Button.TextProperty, "取消");
		staticResourceExtension57.Key = "DlgGhostBtn";
		XamlServiceProvider xamlServiceProvider60 = new XamlServiceProvider();
		Type? typeFromHandle119 = typeof(IProvideValueTarget);
		object[] array61 = new object[0 + 7];
		array61[0] = button5;
		array61[1] = grid16;
		array61[2] = verticalStackLayout13;
		array61[3] = border8;
		array61[4] = grid17;
		array61[5] = grid19;
		array61[6] = videoPage;
		object service60;
		xamlServiceProvider60.Add(typeFromHandle119, service60 = new SimpleValueTargetProvider(array61, VisualElement.StyleProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider60.Add(typeof(IReferenceProvider), service60);
		Type? typeFromHandle120 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver60 = new XmlNamespaceResolver();
		xmlNamespaceResolver60.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver60.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver60.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider60.Add(typeFromHandle120, new XamlTypeResolver(xmlNamespaceResolver60, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider60.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(298, 43)));
		object obj60 = ((IMarkupExtension)staticResourceExtension57).ProvideValue((IServiceProvider)xamlServiceProvider60);
		button5.SetValue(VisualElement.StyleProperty, (obj60 == null || !typeof(BindingBase).IsAssignableFrom(obj60.GetType())) ? obj60 : obj60);
		button5.Clicked += videoPage.StopCancel_Clicked;
		grid16.Children.Add(button5);
		button6.SetValue(Grid.ColumnProperty, 1);
		button6.SetValue(Button.TextProperty, "确定");
		staticResourceExtension58.Key = "DangerBtn";
		XamlServiceProvider xamlServiceProvider61 = new XamlServiceProvider();
		Type? typeFromHandle121 = typeof(IProvideValueTarget);
		object[] array62 = new object[0 + 7];
		array62[0] = button6;
		array62[1] = grid16;
		array62[2] = verticalStackLayout13;
		array62[3] = border8;
		array62[4] = grid17;
		array62[5] = grid19;
		array62[6] = videoPage;
		object service61;
		xamlServiceProvider61.Add(typeFromHandle121, service61 = new SimpleValueTargetProvider(array62, VisualElement.StyleProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider61.Add(typeof(IReferenceProvider), service61);
		Type? typeFromHandle122 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver61 = new XmlNamespaceResolver();
		xmlNamespaceResolver61.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver61.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver61.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider61.Add(typeFromHandle122, new XamlTypeResolver(xmlNamespaceResolver61, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider61.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(300, 59)));
		object obj61 = ((IMarkupExtension)staticResourceExtension58).ProvideValue((IServiceProvider)xamlServiceProvider61);
		button6.SetValue(VisualElement.StyleProperty, (obj61 == null || !typeof(BindingBase).IsAssignableFrom(obj61.GetType())) ? obj61 : obj61);
		button6.SetValue(VisualElement.HeightRequestProperty, 44.0);
		button6.SetValue(Button.CornerRadiusProperty, 10);
		button6.SetValue(Button.FontSizeProperty, 15.0);
		button6.Clicked += videoPage.StopOk_Clicked;
		grid16.Children.Add(button6);
		verticalStackLayout13.Children.Add(grid16);
		border8.SetValue(Border.ContentProperty, verticalStackLayout13);
		grid17.Children.Add(border8);
		grid19.Children.Add(grid17);
		grid18.SetValue(Grid.RowProperty, 0);
		grid18.SetValue(Grid.RowSpanProperty, 6);
		grid18.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		staticResourceExtension59.Key = "OverlayMask";
		XamlServiceProvider xamlServiceProvider62 = new XamlServiceProvider();
		Type? typeFromHandle123 = typeof(IProvideValueTarget);
		object[] array63 = new object[0 + 3];
		array63[0] = grid18;
		array63[1] = grid19;
		array63[2] = videoPage;
		object service62;
		xamlServiceProvider62.Add(typeFromHandle123, service62 = new SimpleValueTargetProvider(array63, VisualElement.BackgroundColorProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider62.Add(typeof(IReferenceProvider), service62);
		Type? typeFromHandle124 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver62 = new XmlNamespaceResolver();
		xmlNamespaceResolver62.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver62.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver62.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider62.Add(typeFromHandle124, new XamlTypeResolver(xmlNamespaceResolver62, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider62.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(315, 15)));
		object obj62 = ((IMarkupExtension)staticResourceExtension59).ProvideValue((IServiceProvider)xamlServiceProvider62);
		grid18.SetValue(VisualElement.BackgroundColorProperty, (obj62 == null || !typeof(BindingBase).IsAssignableFrom(obj62.GetType())) ? obj62 : obj62);
		tapGestureRecognizer3.Tapped += videoPage.ResultOverlay_Tapped;
		grid18.GestureRecognizers.Add(tapGestureRecognizer3);
		staticResourceExtension60.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider63 = new XamlServiceProvider();
		Type? typeFromHandle125 = typeof(IProvideValueTarget);
		object[] array64 = new object[0 + 4];
		array64[0] = border9;
		array64[1] = grid18;
		array64[2] = grid19;
		array64[3] = videoPage;
		object service63;
		xamlServiceProvider63.Add(typeFromHandle125, service63 = new SimpleValueTargetProvider(array64, VisualElement.BackgroundColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider63.Add(typeof(IReferenceProvider), service63);
		Type? typeFromHandle126 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver63 = new XmlNamespaceResolver();
		xmlNamespaceResolver63.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver63.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver63.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider63.Add(typeFromHandle126, new XamlTypeResolver(xmlNamespaceResolver63, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider63.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(319, 21)));
		object obj63 = ((IMarkupExtension)staticResourceExtension60).ProvideValue((IServiceProvider)xamlServiceProvider63);
		border9.SetValue(VisualElement.BackgroundColorProperty, (obj63 == null || !typeof(BindingBase).IsAssignableFrom(obj63.GetType())) ? obj63 : obj63);
		staticResourceExtension61.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider64 = new XamlServiceProvider();
		Type? typeFromHandle127 = typeof(IProvideValueTarget);
		object[] array65 = new object[0 + 4];
		array65[0] = border9;
		array65[1] = grid18;
		array65[2] = grid19;
		array65[3] = videoPage;
		object service64;
		xamlServiceProvider64.Add(typeFromHandle127, service64 = new SimpleValueTargetProvider(array65, Border.StrokeProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider64.Add(typeof(IReferenceProvider), service64);
		Type? typeFromHandle128 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver64 = new XmlNamespaceResolver();
		xmlNamespaceResolver64.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver64.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver64.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider64.Add(typeFromHandle128, new XamlTypeResolver(xmlNamespaceResolver64, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider64.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(319, 63)));
		object obj64 = ((IMarkupExtension)staticResourceExtension61).ProvideValue((IServiceProvider)xamlServiceProvider64);
		border9.SetValue(Border.StrokeProperty, (obj64 == null || !typeof(BindingBase).IsAssignableFrom(obj64.GetType())) ? obj64 : obj64);
		border9.SetValue(Border.StrokeThicknessProperty, 1.0);
		border9.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border9.SetValue(Border.PaddingProperty, new Thickness(16.0, 16.0, 16.0, 16.0));
		border9.SetValue(View.MarginProperty, new Thickness(16.0, 16.0, 16.0, 16.0));
		border9.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		verticalStackLayout14.SetValue(StackBase.SpacingProperty, 12.0);
		label30.SetValue(Label.TextProperty, "");
		DesignV2.BindText(label30, "TextPrimary");
		label30.SetValue(Label.FontSizeProperty, DesignV2.FontTitle);
		label30.SetValue(Label.FontAttributesProperty, FontAttributes.Bold);
		verticalStackLayout14.Children.Add(label30);
		label31.SetValue(Label.TextProperty, "");
		staticResourceExtension62.Key = "TextBody";
		XamlServiceProvider xamlServiceProvider65 = new XamlServiceProvider();
		Type? typeFromHandle129 = typeof(IProvideValueTarget);
		object[] array66 = new object[0 + 6];
		array66[0] = label31;
		array66[1] = verticalStackLayout14;
		array66[2] = border9;
		array66[3] = grid18;
		array66[4] = grid19;
		array66[5] = videoPage;
		object service65;
		xamlServiceProvider65.Add(typeFromHandle129, service65 = new SimpleValueTargetProvider(array66, Label.TextColorProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider65.Add(typeof(IReferenceProvider), service65);
		Type? typeFromHandle130 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver65 = new XmlNamespaceResolver();
		xmlNamespaceResolver65.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver65.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver65.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider65.Add(typeFromHandle130, new XamlTypeResolver(xmlNamespaceResolver65, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider65.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(325, 55)));
		object obj65 = ((IMarkupExtension)staticResourceExtension62).ProvideValue((IServiceProvider)xamlServiceProvider65);
		label31.SetValue(Label.TextColorProperty, (obj65 == null || !typeof(BindingBase).IsAssignableFrom(obj65.GetType())) ? obj65 : obj65);
		label31.SetValue(Label.FontSizeProperty, DesignV2.FontBody);
		label31.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		DesignV2.BindText(label31, "TextSecondary");
		verticalStackLayout14.Children.Add(label31);
		button7.SetValue(Button.TextProperty, "确定");
		staticResourceExtension63.Key = "DlgBtn";
		XamlServiceProvider xamlServiceProvider66 = new XamlServiceProvider();
		Type? typeFromHandle131 = typeof(IProvideValueTarget);
		object[] array67 = new object[0 + 6];
		array67[0] = button7;
		array67[1] = verticalStackLayout14;
		array67[2] = border9;
		array67[3] = grid18;
		array67[4] = grid19;
		array67[5] = videoPage;
		object service66;
		xamlServiceProvider66.Add(typeFromHandle131, service66 = new SimpleValueTargetProvider(array67, VisualElement.StyleProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider66.Add(typeof(IReferenceProvider), service66);
		Type? typeFromHandle132 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver66 = new XmlNamespaceResolver();
		xmlNamespaceResolver66.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver66.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver66.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider66.Add(typeFromHandle132, new XamlTypeResolver(xmlNamespaceResolver66, typeof(VideoJobPageBase).Assembly));
		xamlServiceProvider66.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(327, 60)));
		object obj66 = ((IMarkupExtension)staticResourceExtension63).ProvideValue((IServiceProvider)xamlServiceProvider66);
		button7.SetValue(VisualElement.StyleProperty, (obj66 == null || !typeof(BindingBase).IsAssignableFrom(obj66.GetType())) ? obj66 : obj66);
		button7.Clicked += videoPage.ResultOkBtn_Clicked;
		verticalStackLayout14.Children.Add(button7);
		border9.SetValue(Border.ContentProperty, verticalStackLayout14);
		grid18.Children.Add(border9);
		grid19.Children.Add(grid18);
		videoPage.SetValue(ContentPage.ContentProperty, grid19);
	}
}
