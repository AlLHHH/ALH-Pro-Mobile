using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ALHProMobile.Controls;
using ALHProMobile.Resources.Styles;
using ALHProMobile.Services;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Controls.Xaml.Internals;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;

namespace ALHProMobile.Views;

[XamlFilePath("Views\\UpscalePage.xaml")]
public class UpscalePage : ContentPage
{
	public class ImageItem : INotifyPropertyChanged
	{
		private string _status = "待处理";

		private Color _statusColor = DesignV2.TextTertiary;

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

		public ImageSource Thumb => ImageSource.FromFile(Path);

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

		public Color StatusColor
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

		public event PropertyChangedEventHandler? PropertyChanged;

		internal void RefreshTheme() => OnChanged(nameof(StatusColor));

		private void OnChanged([CallerMemberName] string? name = null)
		{
			this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}
	}

	[CompilerGenerated]
	private sealed class _003CInitializeComponent_003E_anonXamlCDataTemplate_0
	{
		internal object[] parentValues;

		internal UpscalePage root;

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
			BindingExtension bindingExtension = new BindingExtension();
			Image image = new Image();
			BindingExtension bindingExtension2 = new BindingExtension();
			Label label = new Label();
			BindingExtension bindingExtension3 = new BindingExtension();
			BindingExtension bindingExtension4 = new BindingExtension();
			Label label2 = new Label();
			VerticalStackLayout verticalStackLayout = new VerticalStackLayout();
			StaticResourceExtension staticResourceExtension = new StaticResourceExtension();
			StaticResourceExtension staticResourceExtension2 = new StaticResourceExtension();
			BindingExtension bindingExtension5 = new BindingExtension();
			TapGestureRecognizer tapGestureRecognizer = new TapGestureRecognizer();
			StaticResourceExtension staticResourceExtension3 = new StaticResourceExtension();
			Label label3 = new Label();
			Border border = new Border();
			Grid grid = new Grid();
			NameScope nameScope346 = new NameScope();
			NameScope.SetNameScope(grid, nameScope346);
			image.transientNamescope = nameScope346;
			verticalStackLayout.transientNamescope = nameScope346;
			label.transientNamescope = nameScope346;
			label2.transientNamescope = nameScope346;
			border.transientNamescope = nameScope346;
			tapGestureRecognizer.transientNamescope = nameScope346;
			label3.transientNamescope = nameScope346;
			grid.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(0.0, 4.0));
			grid.SetValue(VisualElement.MinimumHeightRequestProperty, 56.0);
			grid.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
			grid.SetValue(Grid.ColumnSpacingProperty, 12.0);
			bindingExtension.Path = "Thumb";
			BindingBase binding = ((IMarkupExtension<BindingBase>)bindingExtension).ProvideValue((IServiceProvider)null);
			image.SetBinding(Image.SourceProperty, binding);
			image.SetValue(VisualElement.WidthRequestProperty, 48.0);
			image.SetValue(VisualElement.HeightRequestProperty, 48.0);
			image.SetValue(Image.AspectProperty, Aspect.AspectFill);
			// 48dp 圆角缩略图：Border 会把内容裁到 StrokeShape 内，行内左右不再叠加额外缩进。
			Border thumbFrame = new Border();
			thumbFrame.SetValue(Grid.ColumnProperty, 0);
			thumbFrame.SetValue(VisualElement.WidthRequestProperty, 48.0);
			thumbFrame.SetValue(VisualElement.HeightRequestProperty, 48.0);
			DesignV2.BindBg(thumbFrame, "Surface2");
			thumbFrame.SetValue(Border.StrokeThicknessProperty, 0.0);
			thumbFrame.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(DesignV2.RadiusSmall)
			});
			thumbFrame.SetValue(Border.ContentProperty, image);
			thumbFrame.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			grid.Children.Add(thumbFrame);
			verticalStackLayout.SetValue(Grid.ColumnProperty, 1);
			verticalStackLayout.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			verticalStackLayout.SetValue(StackBase.SpacingProperty, 2.0);
			bindingExtension2.Path = "Name";
			BindingBase binding2 = ((IMarkupExtension<BindingBase>)bindingExtension2).ProvideValue((IServiceProvider)null);
			label.SetBinding(Label.TextProperty, binding2);
			label.SetValue(Label.FontSizeProperty, 14.0);
			label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
			label.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
			verticalStackLayout.Children.Add(label);
			bindingExtension3.Path = "Status";
			BindingBase binding3 = ((IMarkupExtension<BindingBase>)bindingExtension3).ProvideValue((IServiceProvider)null);
			label2.SetBinding(Label.TextProperty, binding3);
			label2.SetValue(Label.FontSizeProperty, 12.0);
			bindingExtension4.Path = "StatusColor";
			BindingBase binding4 = ((IMarkupExtension<BindingBase>)bindingExtension4).ProvideValue((IServiceProvider)null);
			label2.SetBinding(Label.TextColorProperty, binding4);
			label2.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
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
			xamlServiceProvider.Add(typeFromHandle, service = new SimpleValueTargetProvider(array, Border.StrokeProperty, new NameScope[9] { nameScope346, nameScope346, nameScope346, nameScope62, nameScope58, nameScope46, nameScope36, nameScope6, nameScope }, notused: false));
			xamlServiceProvider.Add(typeof(IReferenceProvider), service);
			Type? typeFromHandle2 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver = new XmlNamespaceResolver();
			xmlNamespaceResolver.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider.Add(typeFromHandle2, new XamlTypeResolver(xmlNamespaceResolver, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_0).Assembly));
			xamlServiceProvider.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(51, 41)));
			object obj = ((IMarkupExtension)staticResourceExtension).ProvideValue((IServiceProvider)xamlServiceProvider);
			border.SetValue(Border.StrokeProperty, (obj == null || !typeof(BindingBase).IsAssignableFrom(obj.GetType())) ? obj : obj);
			border.SetValue(Border.StrokeThicknessProperty, 0.0);
			border.SetValue(Border.StrokeShapeProperty, new Ellipse());
			staticResourceExtension2.Key = "CardBg";
			XamlServiceProvider xamlServiceProvider2 = new XamlServiceProvider();
			Type? typeFromHandle3 = typeof(IProvideValueTarget);
			int length2;
			object[] array2 = new object[(length2 = parentValues.Length) + 2];
			Array.Copy(parentValues, 0, array2, 2, length2);
			array2[0] = border;
			array2[1] = grid;
			object service2;
			xamlServiceProvider2.Add(typeFromHandle3, service2 = new SimpleValueTargetProvider(array2, VisualElement.BackgroundColorProperty, new NameScope[9] { nameScope346, nameScope346, nameScope346, nameScope62, nameScope58, nameScope46, nameScope36, nameScope6, nameScope }, notused: false));
			xamlServiceProvider2.Add(typeof(IReferenceProvider), service2);
			Type? typeFromHandle4 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver2 = new XmlNamespaceResolver();
			xmlNamespaceResolver2.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver2.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver2.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider2.Add(typeFromHandle4, new XamlTypeResolver(xmlNamespaceResolver2, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_0).Assembly));
			xamlServiceProvider2.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(52, 73)));
			object obj2 = ((IMarkupExtension)staticResourceExtension2).ProvideValue((IServiceProvider)xamlServiceProvider2);
			border.SetValue(VisualElement.BackgroundColorProperty, (obj2 == null || !typeof(BindingBase).IsAssignableFrom(obj2.GetType())) ? obj2 : obj2);
			// 只显示随主题变化的删除图标，保留完整点击区。
			border.BackgroundColor = Colors.Transparent;
			border.Background = Microsoft.Maui.Controls.Brush.Transparent;
			border.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border.SetValue(View.HorizontalOptionsProperty, LayoutOptions.End);
			tapGestureRecognizer.Tapped += root.RemoveImage_Tapped;
			bindingExtension5.Path = ".";
			BindingBase binding5 = ((IMarkupExtension<BindingBase>)bindingExtension5).ProvideValue((IServiceProvider)null);
			tapGestureRecognizer.SetBinding(TapGestureRecognizer.CommandParameterProperty, binding5);
			border.GestureRecognizers.Add(tapGestureRecognizer);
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
			xamlServiceProvider3.Add(typeFromHandle5, service3 = new SimpleValueTargetProvider(array3, Label.TextColorProperty, new NameScope[10] { nameScope346, nameScope346, nameScope346, nameScope346, nameScope62, nameScope58, nameScope46, nameScope36, nameScope6, nameScope }, notused: false));
			xamlServiceProvider3.Add(typeof(IReferenceProvider), service3);
			Type? typeFromHandle6 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver3 = new XmlNamespaceResolver();
			xmlNamespaceResolver3.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver3.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver3.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider3.Add(typeFromHandle6, new XamlTypeResolver(xmlNamespaceResolver3, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_0).Assembly));
			xamlServiceProvider3.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(57, 53)));
			object obj3 = ((IMarkupExtension)staticResourceExtension3).ProvideValue((IServiceProvider)xamlServiceProvider3);
			label3.SetValue(Label.TextColorProperty, (obj3 == null || !typeof(BindingBase).IsAssignableFrom(obj3.GetType())) ? obj3 : obj3);
			label3.SetValue(Label.FontSizeProperty, 14.0);
			label3.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			label3.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border.SetValue(Border.ContentProperty, label3);
			border.SetValue(Border.PaddingProperty, new Thickness(0.0));
			Image delIcon = new Image { StyleId = "ALHDeleteIcon" };
			delIcon.SetValue(Image.SourceProperty, ImageSource.FromFile("icon_delete.png"));
			delIcon.SetValue(VisualElement.WidthRequestProperty, 20.0);
			delIcon.SetValue(VisualElement.HeightRequestProperty, 20.0);
			delIcon.SetValue(Image.AspectProperty, Aspect.AspectFit);
			delIcon.SetValue(View.InputTransparentProperty, true);
			delIcon.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			delIcon.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border.SetValue(Border.ContentProperty, delIcon);
			grid.Children.Add(border);
			return grid;
		}
	}

	private bool _historyShown;

	private readonly ObservableCollection<ImageItem> _items = new ObservableCollection<ImageItem>();

	private CancellationTokenSource? _cts;

	private IDispatcherTimer? _timer;

	private string _lastMsg = "";

	private bool? _ctlBusy;

	private Stopwatch _sw = new Stopwatch();

	private readonly ProgressEta _eta = new ProgressEta();

	// ── Design V2（Wave 2-A）新增的视觉状态，与业务字段完全隔离 ──
	private Border _pickCard;

	private Border _logToggleRow;

	private Label _logChevron;

	private bool _logExpanded;

	private bool _logSync;

	private VerticalStackLayout _moreParamsPanel;

	private Label _moreParamsChevron;

	private Border _moreToggleRow;

	private bool _moreParamsExpanded;

	private bool _enterAnimated;

	private int _progressToken;

	// 手机端交互状态：选图/开始/停止/导出各自独立上锁，避免异步间隙重入。
	private const string PickHintDefault = "支持 JPG / PNG / WebP";

	private const string BlurHintDefault = "";

	private Label _pickHint;

	private PillGroup BlurRepairPills;

	private Label _blurHintLabel;

	private int _blurHintSeq;

	private bool _picking;

	private bool _starting;

	private bool _exporting => _cts != null && (JobHost.Msg.StartsWith("正在保存", StringComparison.Ordinal) ||
		JobHost.Msg.Contains("正在保存到相册", StringComparison.Ordinal));

	private bool _cancelPending;

	private int _runSeq;

	private int _jobUiPending;

	private int _logAnimToken;

	private int _moreAnimToken;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Button PickBtn;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private Border ListCard;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private VerticalStackLayout Placeholder;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private CollectionView ImageList;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ActivityIndicator Busy;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private ScrollView ParamScroll;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup ModelPills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup ScalePills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup DenoisePills;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow ClaritySlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow SharpenSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow UnsharpSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow DehazeSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow DetailSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private SlideRow DeblurSlider;

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	private PillGroup FmtPills;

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
		ResultOverlay.Opacity = 1.0;
		StopOverlay.IsVisible = false;
		StopOverlay.Opacity = 1.0;
		JobHost.Changed -= OnJobChanged;
		JobHost.Changed += OnJobChanged;
		ApplyListCardHeight();
		RestoreRunControls(force: true);
		if (!_historyShown)
		{
			ShowHistoryHint();
		}
		DesignV2.RefreshCardShadows(this, DesignV2.IsDarkTheme);
		if (!_enterAnimated)
		{
			_enterAnimated = true;
			DesignV2.AnimatePageEnter(ParamScroll as VisualElement ?? Content as VisualElement);
		}
		else if (ParamScroll != null)
		{
			SpringMotion.AnimateTabEnter(ParamScroll, SpringMotion.LastTabDirection);
		}
	}

	protected override void OnDisappearing()
	{
		JobHost.Changed -= OnJobChanged;
		base.OnDisappearing();
	}

	public UpscalePage()
	{
		InitializeComponent();
		DesignV2.TrackPage(this, static page => { foreach (var item in page._items) item.RefreshTheme(); });
		ImageList.ItemsSource = _items;
		ScalePills.SetOptions(new string[3] { "2x", "3x", "4x" });
		DenoisePills.SetOptions(new string[4] { "关", "弱", "中", "强" });
		FmtPills.SetOptions(new string[2] { "PNG", "JPG" });
		InitModelPills();
		InitBlurRepairPills();
		ScalePills.SelectionChanged += delegate
		{
			RefreshBlurHintAsync();
		};
		SetBlurHintText(BlurHintDefault);
		SizeChanged += delegate
		{
			ApplyListCardHeight();
		};
		ApplyListCardHeight();
		AppSettings.ShowLogChanged += delegate(bool on)
		{
			if (on)
			{
				return;
			}
			try
			{
				MainThread.BeginInvokeOnMainThread(delegate
				{
					LogBox.IsVisible = false;
				});
			}
			catch
			{
			}
		};
		ShowHistoryHint();
	}

	private void InitModelPills()
	{
		ModelPills.SetOptions(new string[4] { "通用", "动漫", "细节", "降噪修复" });
		ModelPills.Select(Math.Clamp(AppSettings.UpscaleModel, 0, 3));
		ModelPills.SelectionChanged += delegate
		{
			AppSettings.UpscaleModel = ModelPills.SelectedIndex;
			RefreshBlurHintAsync();
		};
	}

	private void InitBlurRepairPills()
	{
		BlurRepairPills.SetOptions(new[] { "自动", "25%", "50%", "75%", "关" });
		BlurRepairPills.Select(BlurPreScalePolicy.ToPill(AppSettings.BlurRepairModeValue));
		BlurRepairPills.SelectionChanged += delegate
		{
			AppSettings.BlurRepairModeValue = (int)CurrentBlurRepairMode();
			RefreshBlurHintAsync();
		};
	}

	private double CurrentScale()
	{
		return ScalePills.SelectedIndex switch
		{
			1 => 3.0,
			2 => 4.0,
			_ => 2.0,
		};
	}

	private BlurRepairMode CurrentBlurRepairMode()
	{
		return BlurPreScalePolicy.FromPill(BlurRepairPills.SelectedIndex);
	}

	private void SetBlurHintText(string text)
	{
		try
		{
			if (MainThread.IsMainThread)
			{
				if (_blurHintLabel != null)
				{
					_blurHintLabel.Text = text;
					_blurHintLabel.IsVisible = !string.IsNullOrWhiteSpace(text);
				}
			}
			else
			{
				MainThread.BeginInvokeOnMainThread(delegate
				{
					if (_blurHintLabel != null)
					{
						_blurHintLabel.Text = text;
						_blurHintLabel.IsVisible = !string.IsNullOrWhiteSpace(text);
					}
				});
			}
		}
		catch
		{
		}
	}

	/// <summary>选图/切换模型/倍率/糊图模式后在后台线程检测 E 并更新提示，不阻塞 UI 主线程。</summary>
	private async void RefreshBlurHintAsync()
	{
		if (_items.Count == 0)
		{
			Interlocked.Increment(ref _blurHintSeq);
			SetBlurHintText(BlurHintDefault);
			return;
		}
		int seq = Interlocked.Increment(ref _blurHintSeq);
		ImageItem item = _items[_items.Count - 1];
		double scale = CurrentScale();
		BlurRepairMode mode = CurrentBlurRepairMode();
		int modelIndex = Math.Clamp(ModelPills.SelectedIndex, 0, 3);
		string path = item.Path;
		try
		{
			var result = await Task.Run(delegate
			{
				using SkiaSharp.SKBitmap bmp = FrameTools.Decode(path);
				byte[] gray = UpscaleService.ToGray8(bmp);
				double edge = BlurPreScalePolicy.EstimateBlurWidth(gray, bmp.Width, bmp.Height);
				BlurPreScalePlan plan = BlurPreScalePolicy.Plan(bmp.Width, bmp.Height, scale, mode, edge);
				string advice = "";
				if (modelIndex == 2 && plan.Severity != BlurSeverity.None)
				{
					advice = BlurPreScalePolicy.ModelAdviceFor(plan, BlurModelKind.Lsdir);
				}
				return (plan, advice);
			});
			if (seq != Volatile.Read(ref _blurHintSeq))
			{
				return;
			}
			string hint = result.plan.Message;
			if (!string.IsNullOrEmpty(result.advice))
			{
				hint = hint + "\n" + result.advice;
			}
			SetBlurHintText(hint);
		}
		catch (Exception ex)
		{
			if (seq == Volatile.Read(ref _blurHintSeq))
			{
				SetBlurHintText("清晰度检测失败: " + ex.GetType().Name);
			}
		}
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

	private async void RemoveImage_Tapped(object sender, TappedEventArgs e)
	{
		object parameter = e.Parameter;
		if (!(parameter is ImageItem item))
		{
			return;
		}
		if (_starting || _cts != null || Busy.IsRunning)
		{
			await DisplayAlert("提示", "处理期间无法删除,请先停止任务", "确定");
			return;
		}
		if (_exporting)
		{
			await DisplayAlert("提示", "正在保存处理结果,请稍候再删除", "确定");
			return;
		}
		if (_picking)
		{
			await DisplayAlert("提示", "正在加入照片,请稍候再删除", "确定");
			return;
		}
		// Design V2：删掉旧的 90ms FadeTo(0.6)→(1.0) 闪屏——那种忽明忽暗正是廉价感的来源。
		// 列表自身有一次重排，删除后不再做任何透明度动画。
		_items.Remove(item);
		try
		{
			File.Delete(item.Path);
		}
		catch
		{
		}
		if (_items.Count == 0)
		{
			ImageList.IsVisible = false;
			Placeholder.IsVisible = true;
			Interlocked.Increment(ref _blurHintSeq);
			SetBlurHintText(BlurHintDefault);
		}
		else
		{
			RefreshBlurHintAsync();
		}
		ApplyListCardHeight();
		RestoreRunControls(force: true);
	}

	private void ApplyListCardHeight()
	{
		// 列表卡夹在页头与固定操作区之间：矮屏按页面高度收紧上限，给下方参数/日志留出可滚动空间；
		// 列表内部仍可独立滚动，长列表不会把参数区挤没。
		// 列表行：上下 4dp + 48dp 缩略图 + 卡片上下各 16dp 内边距，单行 56dp。
		double pageHeight = Height;
		double populatedCap = ((pageHeight > 0.0) ? Math.Clamp(pageHeight * 0.28, 144.0, 304.0) : 304.0);
		double emptyHeight = ((pageHeight > 0.0) ? Math.Clamp(pageHeight * 0.2, 112.0, 140.0) : 140.0);
		ListCard.IsVisible = _items.Count > 0;
		ListCard.HeightRequest = ((_items.Count == 0) ? emptyHeight : Math.Min(populatedCap, 32.0 + 56.0 * (double)_items.Count));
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

	private async void PickBtn_Clicked(object sender, EventArgs e)
	{
		// 系统选片器是异步的：不加上锁时，连点输入卡会叠开多个选片器，同一批照片被导入两次。
		if (_picking || _starting || _exporting || _cts != null)
		{
			return;
		}
		_picking = true;
		PickBtn.IsEnabled = false;
		RestoreRunControls(force: true);
		SetPickHint("正在打开相册…");
		AppDebug.LogAction("图片页:选择图片");
		try
		{
			IEnumerable<FileResult> enumerable = await FilePicker.Default.PickMultipleAsync(new PickOptions
			{
				PickerTitle = "选择照片",
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					[DevicePlatform.Android] = new string[1] { "image/*" },
					[DevicePlatform.iOS] = new string[1] { "public.image" },
					[DevicePlatform.WinUI] = new string[3] { ".jpg", ".png", ".webp" }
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
				FileResult item = files[index];
				SetPickHint($"正在加入 {index + 1}/{files.Count}…");
				string given = item.FileName ?? "";
				try
				{
					string src = System.IO.Path.Combine(FileSystem.CacheDirectory, $"src_{Guid.NewGuid():N}{System.IO.Path.GetExtension(given)}");
					using (Stream s = await item.OpenReadAsync())
					{
						using FileStream d = File.Create(src);
						await s.CopyToAsync(d);
					}
					_items.Add(new ImageItem
					{
						Path = src,
						DisplayName = given
					});
					added++;
				}
				catch (Exception ex)
				{
					skipped++;
					AppDebug.Log($"⚠ 这张照片没能加入队列: {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
				}
			}
			if (added > 0)
			{
				Placeholder.IsVisible = false;
				ImageList.IsVisible = true;
				ApplyListCardHeight();
				RefreshBlurHintAsync();
			}
			if (skipped > 0)
			{
				await DisplayAlert("部分图片未加入", $"{skipped} 张图片读不出来,已跳过;成功加入 {added} 张。", "确定");
			}
		}
		catch (Exception ex2)
		{
			await DisplayAlert("操作失败", "选择图片失败: " + ex2.Message, "确定");
		}
		finally
		{
			_picking = false;
			SetPickHint(PickHintDefault);
			RestoreRunControls(force: true);
		}
	}

	private async void RunBtn_Clicked(object sender, EventArgs e)
	{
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
			await RunUpscaleBatchAsync();
		}
		catch (Exception ex)
		{
			// 兜底：任何在进入内层 try 之前抛出的异常都不能让 async void 崩掉进程或把界面留在“处理中”。
			AbortRunUi();
			StatusBox.IsVisible = true;
			Status.Text = "❌ " + ex.Message.Split('\n')[0];
			AppDebug.LogException("图片页:开始处理异常", ex);
		}
		finally
		{
			_starting = false;
			RestoreRunControls(force: true);
		}
	}

	/// <summary>真正的批处理主体；按钮外观、重入锁与异常兜底由 <see cref="RunBtn_Clicked"/> 负责。</summary>
	private async Task RunUpscaleBatchAsync()
	{
		AppDebug.LogAction("图片页:开始处理");
		if (_items.Count == 0)
		{
			return;
		}
		if (!NativeProbe.Ready(out string why))
		{
			StatusBox.IsVisible = true;
			Status.Text = why;
			return;
		}
		double scale = ScalePills.SelectedIndex switch
		{
			1 => 3, 
			2 => 4, 
			_ => 2, 
		};
		BlurRepairMode blurMode = CurrentBlurRepairMode();
		int blurModeValue = (int)blurMode;
		int denoise = DenoisePills.SelectedIndex switch
		{
			3 => 3, 
			2 => 2, 
			1 => 1, 
			_ => 0, 
		};
		int clarity = (int)ClaritySlider.Value;
		int sharpen = (int)SharpenSlider.Value;
		int unsharp = (int)UnsharpSlider.Value;
		int dehaze = (int)DehazeSlider.Value;
		int detail = (int)DetailSlider.Value;
		int deblur = (int)DeblurSlider.Value;
		bool jpeg = FmtPills.SelectedIndex >= 1;
		string ext = (jpeg ? ".jpg" : ".png");
		if (JobHost.Busy)
		{
			await DisplayAlert("提示", "已有任务在跑,请先等它结束或点停止。", "确定");
			return;
		}
		int runId = ++_runSeq;
		_cts = new CancellationTokenSource();
		RunOwner.Cts = _cts;
		_cancelPending = false;
		CancelBtn.Text = "停止";
		CancelBtn.IsEnabled = true;
		PauseBtn.IsEnabled = true;
		Busy.IsVisible = true;
		Busy.IsRunning = true;
		RunBtn.IsVisible = false;
		PickBtn.IsEnabled = false;
		RunCtlBar.IsVisible = true;
		JobPause.Reset();
		PauseBtn.Text = "暂停";
		StatusBox.IsVisible = true;
		LogBox.IsVisible = AppSettings.ShowLogPanel;
		ProgBar.IsVisible = true;
		ProgBar.CancelAnimations();
		ProgBar.Progress = 0.0;
		LockHint.IsVisible = true;
		foreach (ImageItem item4 in _items)
		{
			item4.Result = null;
			item4.Status = "待处理";
			item4.StatusColor = DesignV2.TextTertiary;
		}
		AppDebug.Clear();
		AppDebug.LogSessionHeader("图片放大");
		try
		{
			string[] array = AppSettings.SnapshotText().Split('\n');
			foreach (string text in array)
			{
				AppDebug.LogD("  " + text.TrimEnd('\r'));
			}
		}
		catch
		{
		}
		AppDebug.Log("=== 图片处理开始(参数已锁定) ===");
		AppDebug.Log($"本次参数: 倍率 {UpscaleService.ScaleLabel(scale)} · 糊图修复 {AppSettings.BlurRepairModeName(blurModeValue)} · 降噪 {denoise} · 清晰度 {clarity} · 锐化 {sharpen} · 钝化蒙版 {unsharp} · 去雾 {dehaze} · 细节 {detail} · 去模糊 {deblur} · 格式 {(jpeg ? "JPG" : "PNG")}");
		AppDebug.Log($"待处理: {_items.Count} 张");
		try
		{
			int num = 0;
			foreach (ImageItem item5 in _items.ToList())
			{
				if (num++ >= 50)
				{
					AppDebug.Log($"  · …其余 {_items.Count - 50} 张略");
					break;
				}
				AppDebug.Log("  · 输入大小 " + AppDebug.FileSizeText(item5.Path));
			}
		}
		catch
		{
		}
		Stopwatch sw = (_sw = Stopwatch.StartNew());
		_eta.Reset();
		_lastMsg = "准备中…";
		var inputs = _items.ToArray();
		bool screenKept = false;
		int done = 0;
		int failed = 0;
		try
		{
			await JobHost.EnsureNotifyPermissionAsync();
			await GallerySaver.PrepareAsync();
			if (JobHost.Busy) throw new InvalidOperationException("已有任务在处理");
			ScreenKeeper.Begin();
			screenKept = true;
			var source = _cts;
			int total = _items.Count;
			_timer = base.Dispatcher.CreateTimer();
			_timer.Interval = TimeSpan.FromSeconds(1.0);
			_timer.Tick += delegate
			{
				if (_exporting && !_cancelPending) Status.Text = JobHost.Msg;
				else RefreshStatusText();
			};
			_timer.Start();
			void Post(Action action)
			{
				try { MainThread.BeginInvokeOnMainThread(() =>
				{
					try { if (runId == _runSeq) action(); }
					catch (Exception e) { AppDebug.LogD("图片界面已离开 " + e.Message); }
				}); } catch (Exception e) { AppDebug.LogD("图片刷新失败 " + e.Message); }
			}

			var result = await MediaBatch.Start("图片放大", false, source, async (publisher, token) =>
			{
				JobMetrics.Stage("图片放大");
				foreach (ImageItem item in inputs)
				{
					token.ThrowIfCancellationRequested();
					int index = done + failed;
					JobMetrics.Frame(index + 1);
					var prog = new CoalescedProgress((pct, msg) =>
					{
						if (index != done + failed) return;
						ApplyRunProgress(runId, (index * 100 + Math.Clamp(pct, 0, 100)) / total, $"{index + 1}/{total} · {msg}");
					}, (pct, msg) =>
					{
						if (index == done + failed && !token.IsCancellationRequested)
							JobHost.Report(Math.Min(98, (index * 100 + Math.Clamp(pct, 0, 100)) / total), $"{index + 1}/{total} · {msg}");
					});
					Post(() => { item.Status = "处理中…"; item.StatusColor = DesignV2.Warning; });
					string output = System.IO.Path.Combine(FileSystem.CacheDirectory, $"upx_{Guid.NewGuid():N}_{scale:0}x{ext}");
					try
					{
						var size = await UpscaleService.UpscaleAsync(item.Path, output, scale, denoise, clarity, sharpen, unsharp, dehaze, detail, deblur, jpeg, prog, token, modelIndex: ModelPills.SelectedIndex, blurRepairMode: blurMode).ConfigureAwait(false);
						token.ThrowIfCancellationRequested();
						int savePct = index + 1 >= total ? 99 : Math.Min(98, (index + 1) * 100 / total);
						await publisher.PublishAsync(output, token, index, total, savePct).ConfigureAwait(false);
						done++;
						Post(() => { item.Result = output; item.Status = $"完成 {size.Item1}×{size.Item2}"; item.StatusColor = DesignV2.TextPrimary; });
					}
					catch (OperationCanceledException) { throw; }
					catch (Exception ex)
					{
						failed++;
						Post(() => { item.Status = "失败 " + AppDebug.FailText(ex); item.StatusColor = DesignV2.Danger; });
						AppDebug.LogException("图片失败", ex, 2);
					}
					int batchPercent = (done + failed) * 100 / total;
					string status = $"已处理 {done + failed}/{total}";
					JobHost.Report(Math.Min(98, batchPercent), status);
					Post(() => ApplyRunProgress(runId, batchPercent, status));
					AppDebug.LogD($"图片批量进度 {done + failed}/{total} · {batchPercent}%");
				}
				return (failed, 0);
			});
			FinishStatus();
			Status.Text = result.Message;
			if (result.Stopped == 0) ShowResult("处理结果", result.Message);
		}
		catch (OperationCanceledException)
		{
			Status.Text = "已停止";
			AppDebug.Log("任务被用户停止");
			return;
		}
		catch (Exception ex4)
		{
			Status.Text = "❌ " + ex4.Message.Split('\n')[0];
			AppDebug.LogException("UpscalePage 任务", ex4);
			return;
		}
		finally
		{
			bool flag = _cts?.IsCancellationRequested ?? false;
			if (screenKept)
			{
				try
				{
					ScreenKeeper.End();
				}
				catch
				{
				}
			}
			if (RunOwner.Cts == _cts)
			{
				RunOwner.Cts = null;
			}
			try
			{
				_cts?.Dispose();
			}
			catch
			{
			}
			_cts = null;
			_runSeq++;
			_cancelPending = false;
			try
			{
				_timer?.Stop();
			}
			catch
			{
			}
			_timer = null;
			Busy.IsVisible = false;
			Busy.IsRunning = false;
			RunCtlBar.IsVisible = false;
			StopOverlay.IsVisible = false;
			JobPause.Reset();
			PauseBtn.Text = "暂停";
			PauseBtn.IsEnabled = true;
			CancelBtn.Text = "停止";
			CancelBtn.IsEnabled = true;
			ProgBar.IsVisible = false;
			StatusBox.IsVisible = true;
			LockHint.IsVisible = false;
			try
			{
				AppDebug.Log($"===== 图片放大结束: 成功 {done}/{_items.Count} · 总耗时 {sw.Elapsed.TotalSeconds:0.##} 秒 · 平均 {((done > 0) ? (sw.Elapsed.TotalSeconds / (double)done) : 0.0):0.##} 秒/张{(flag ? " · 已停止" : "")} =====");
			}
			catch
			{
			}
			LogTail.Finish(LogScroll, LogLabel);
		}
	}

	private void ApplyRunProgress(int runId, int pct, string msg)
	{
		// 停止中不再让迟到的进度把“正在停止…”覆盖回“分块 3/9”；最终由 finally 落“已停止/完成”。
		if (runId != _runSeq || _cts == null || _cancelPending)
		{
			return;
		}
		double value = Math.Clamp((double)pct / 100.0, 0.0, 1.0);
		if (value > ProgBar.Progress)
		{
			SetProgressSmooth(value);
		}
		if (!string.IsNullOrEmpty(msg))
		{
			_lastMsg = msg;
		}
		RefreshStatusText();
		AppDebug.Live(string.IsNullOrEmpty(msg) ? null : msg);
		LogTail.Append(LogScroll, LogLabel);
	}

	private void AbortRunUi()
	{
		try
		{
			ScreenKeeper.End();
		}
		catch
		{
		}
		try
		{
			if (RunOwner.Cts == _cts)
			{
				RunOwner.Cts = null;
			}
		}
		catch
		{
		}
		try
		{
			_cts?.Dispose();
		}
		catch
		{
		}
		_cts = null;
		_runSeq++;
		_cancelPending = false;
		try
		{
			_timer?.Stop();
		}
		catch
		{
		}
		_timer = null;
		Busy.IsVisible = false;
		Busy.IsRunning = false;
		RunCtlBar.IsVisible = false;
		RunBtn.IsVisible = true;
		StopOverlay.IsVisible = false;
		ProgBar.IsVisible = false;
		LockHint.IsVisible = false;
		JobPause.Reset();
		PauseBtn.Text = "暂停";
		PauseBtn.IsEnabled = true;
		CancelBtn.Text = "停止";
		CancelBtn.IsEnabled = true;
	}

	/// <summary>
	/// 后台进度 -> 单槽合并 -> 主线程应用。渲染/推理线程连续 Report 时只保留最新一条，
	/// 且任何时刻至多排一个 UI 回调；末尾那次 Report 不会丢（Drain 会在退出前复查 pending）。
	/// </summary>
	private sealed class CoalescedProgress : IProgress<(int pct, string msg)>
	{
		private readonly Action<int, string> _apply;

		private readonly object _gate = new object();

		private (int pct, string msg) _latest;

		private bool _pending;

		private bool _scheduled;

		private readonly Action<int, string> _report;

		public CoalescedProgress(Action<int, string> apply, Action<int, string> report)
		{
			_apply = apply;
			_report = report;
		}

		public void Report((int pct, string msg) value)
		{
			_report(value.pct, value.msg);
			bool schedule = false;
			lock (_gate)
			{
				_latest = value;
				_pending = true;
				if (!_scheduled)
				{
					_scheduled = true;
					schedule = true;
				}
			}
			if (!schedule)
			{
				return;
			}
			try
			{
				MainThread.BeginInvokeOnMainThread(Drain);
			}
			catch
			{
				lock (_gate)
				{
					_scheduled = false;
				}
			}
		}

		private void Drain()
		{
			while (true)
			{
				(int, string) value;
				lock (_gate)
				{
					if (!_pending)
					{
						_scheduled = false;
						return;
					}
					value = _latest;
					_pending = false;
				}
				try
				{
					_apply(value.Item1, value.Item2 ?? "");
				}
				catch
				{
				}
			}
		}
	}

	private void FinishStatus()
	{
		_timer?.Stop();
		_timer = null;
		JobHost.SetEta("");
	}

	private void RefreshStatusText()
	{
		if (_cancelPending)
		{
			return;
		}
		if (JobPause.Paused)
		{
			Status.Text = $"已暂停 {JobPause.PausedSeconds:0} 秒 · 点「继续」接着跑";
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
				goto IL_00f9;
			}
		}
		eta = "";
		goto IL_00f9;
		IL_00f9:
		JobHost.SetEta((string)eta);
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
		string text = (string)obj;
		string text2 = ((_lastMsg.Length > 0) ? _lastMsg : "准备中…");
		Status.Text = ((text.Length > 0) ? (text2 + "\n" + text) : text2);
	}

	private void OnJobChanged()
	{
		// JobHost.Report 在进度更新时会同步触发 Changed；用单槽合并，避免每个进度都往主线程塞一次回调。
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
		// 只认本页自己的任务：另一页（视频补帧/超分）在跑时，这里只禁用开始入口并说明原因，
		// 绝不能把它的进度显示成图片任务，更不能让停止按钮去取消别的任务。
		bool mine = _cts != null;
		bool otherBusy = !mine && JobHost.Busy;
		_ctlBusy = otherBusy;
		const string lockText = "处理中:上方参数已锁定,本次不响应调整;停止后可修改";
		if (mine)
		{
			RunCtlBar.IsVisible = true;
			RunBtn.IsVisible = false;
			RunBtn.IsEnabled = false;
			PickBtn.IsEnabled = false;
			LockHint.IsVisible = true;
			LockHint.Text = lockText;
			PauseBtn.IsEnabled = !_cancelPending;
			if (_cancelPending)
			{
				PauseBtn.Text = "暂停";
			}
			else
			{
				string pauseText = (JobPause.Paused ? "继续" : "暂停");
				if (PauseBtn.Text != pauseText)
				{
					PauseBtn.Text = pauseText;
				}
				CancelBtn.Text = "停止";
				CancelBtn.IsEnabled = true;
			}
			return;
		}
		if (otherBusy)
		{
			RunCtlBar.IsVisible = false;
			RunBtn.IsVisible = true;
			RunBtn.IsEnabled = false;
			PickBtn.IsEnabled = !_picking && !_exporting && !_starting;
			LockHint.IsVisible = true;
			LockHint.Text = "另一个任务正在运行或排队,完成或停止后可继续";
		}
		else
		{
			RunCtlBar.IsVisible = false;
			RunBtn.IsVisible = true;
			RunBtn.IsEnabled = _items.Count > 0 && !_starting && !_exporting && !_picking;
			PickBtn.IsEnabled = !_exporting && !_picking && !_starting;
			LockHint.IsVisible = false;
			LockHint.Text = lockText;
			JobPause.Reset();
		}
		PauseBtn.IsEnabled = true;
		if (PauseBtn.Text != "暂停")
		{
			PauseBtn.Text = "暂停";
		}
		CancelBtn.IsEnabled = true;
		if (CancelBtn.Text != "停止")
		{
			CancelBtn.Text = "停止";
		}
	}

	private void PauseBtn_Clicked(object sender, EventArgs e)
	{
		if (_cts == null || _cancelPending)
		{
			return;
		}
		bool flag = !JobPause.Paused;
		JobPause.Set(flag);
		PauseBtn.Text = (flag ? "继续" : "暂停");
		AppDebug.LogAction(flag ? "图片页:暂停" : "图片页:继续");
		JobHost.Report((_cts != null) ? ((int)(ProgBar.Progress * 100.0)) : JobHost.Pct, flag ? "已暂停" : "继续");
		if (!flag)
		{
			Status.Text = _lastMsg;
		}
	}

	private void CancelBtn_Clicked(object sender, EventArgs e)
	{
		if (_cts == null || _cancelPending || !CancelBtn.IsEnabled)
		{
			return;
		}
		AppDebug.LogAction("图片页:点了停止(等确认)");
		ShowOverlayFadeIn(StopOverlay);
	}

	private void StopOverlay_Tapped(object sender, TappedEventArgs e)
	{
		StopOverlay.IsVisible = false;
	}

	private void StopCancel_Clicked(object sender, EventArgs e)
	{
		AppDebug.LogAction("图片页:停止已取消");
		StopOverlay.IsVisible = false;
	}

	private void StopOk_Clicked(object sender, EventArgs e)
	{
		StopOverlay.IsVisible = false;
		if (_cancelPending)
		{
			return;
		}
		CancellationTokenSource cts = _cts ?? RunOwner.Cts;
		if (cts == null)
		{
			return;
		}
		_cancelPending = true;
		AppDebug.LogAction("图片页:确认停止");
		PauseBtn.IsEnabled = false;
		CancelBtn.IsEnabled = false;
		CancelBtn.Text = "停止中…";
		PauseBtn.Text = "暂停";
		StatusBox.IsVisible = true;
		Status.Text = "正在停止…";
		cts.Cancel();
		JobPause.Reset();
	}

	private void ShowResult(string title, string msg)
	{
		StopOverlay.IsVisible = false;
		ResultTitle.Text = title;
		ResultMsg.Text = msg;
		ShowOverlayFadeIn(ResultOverlay);
	}

	private void ResultOkBtn_Clicked(object sender, EventArgs e)
	{
		ResultOverlay.IsVisible = false;
	}

	private void ResultOverlay_Tapped(object sender, TappedEventArgs e)
	{
		ResultOverlay.IsVisible = false;
	}

	// ══════════════════════════════════════════════════════════════════════════
	// Design V2（Wave 2-A）：图片放大页的视觉辅助方法
	// 全部是“纯外观”逻辑：不动 _items / 任务队列 / 参数快照 / 事件订阅。
	// ══════════════════════════════════════════════════════════════════════════

	/// <summary>进度条平滑推进（220ms CubicOut）。先取消上一条动画，并用令牌兜底最终值，绝不堆叠动画。</summary>
	private void SetProgressSmooth(double value)
	{
		try
		{
			double target = Math.Clamp(value, 0.0, 1.0);
			if (Math.Abs(ProgBar.Progress - target) < 0.002)
			{
				return;
			}
			int token = ++_progressToken;
			ProgBar.CancelAnimations();
			_ = AnimateProgressAsync(target, token);
		}
		catch
		{
		}
	}

	private async Task AnimateProgressAsync(double target, int token)
	{
		try
		{
			await ProgBar.ProgressTo(target, 220u, Easing.CubicOut);
		}
		catch
		{
		}
		try
		{
			// 动画被更新的进度打断时，把最终值落到位（只允许最新一次补齐）。
			if (token == _progressToken && Math.Abs(ProgBar.Progress - target) > 0.002)
			{
				ProgBar.Progress = target;
			}
		}
		catch
		{
		}
	}

	/// <summary>输入卡点击：柔和按压反馈 + 复用原来的选图逻辑（PickBtn_Clicked 一行不改）。</summary>
	private void PickCard_Tapped(object sender, TappedEventArgs e)
	{
		if (PickBtn == null || !PickBtn.IsEnabled)
		{
			return;
		}
		_ = AnimatePickCardAsync();
		PickBtn_Clicked(PickBtn, EventArgs.Empty);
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

	/// <summary>处理中把输入卡一起置灰（PickBtn.IsEnabled 仍由原业务代码驱动）。</summary>
	private void PickBtn_PropertyChanged(object sender, PropertyChangedEventArgs e)
	{
		if (e == null || e.PropertyName != "IsEnabled")
		{
			return;
		}
		try
		{
			if (_pickCard != null)
			{
				_pickCard.Opacity = (PickBtn.IsEnabled ? 1.0 : 0.5);
			}
		}
		catch
		{
		}
	}

	/// <summary>运行日志：默认折叠成一行「运行日志 ›」，点击展开 120dp。</summary>
	private void LogToggle_Tapped(object sender, TappedEventArgs e)
	{
		_logExpanded = !_logExpanded;
		try
		{
			if (_logChevron != null)
			{
				_logChevron.Rotation = (_logExpanded ? 90 : 0);
			}
		}
		catch
		{
		}
		UpdateLogToggleSemantics();
		if (_logExpanded)
		{
			ShowLogPanelAnimated();
		}
		else
		{
			HideLogPanelAnimated();
		}
	}

	private void UpdateLogToggleSemantics()
	{
		try
		{
			if (_logToggleRow != null)
			{
				_logToggleRow.SetValue(SemanticProperties.DescriptionProperty, _logExpanded ? "运行日志，已展开，点按收起" : "运行日志，已收起，点按展开");
				_logToggleRow.SetValue(SemanticProperties.HintProperty, "展开或收起实时运行日志");
			}
		}
		catch
		{
		}
	}

	private void UpdateMoreToggleSemantics()
	{
		try
		{
			if (_moreToggleRow != null)
			{
				_moreToggleRow.SetValue(SemanticProperties.DescriptionProperty, _moreParamsExpanded ? "更多增强参数，已展开，点按收起" : "更多增强参数，已收起，点按展开");
				_moreToggleRow.SetValue(SemanticProperties.HintProperty, "展开或收起去雾、细节、去模糊三个滑杆");
			}
		}
		catch
		{
		}
	}

	/// <summary>业务代码仍然直接写 LogBox.IsVisible；这里把它翻译成「开关行可见 + 面板按折叠状态显示」。</summary>
	private void LogBox_PropertyChanged(object sender, PropertyChangedEventArgs e)
	{
		if (_logSync || e == null || e.PropertyName != "IsVisible")
		{
			return;
		}
		_logSync = true;
		try
		{
			bool wanted = LogBox.IsVisible;
			if (_logToggleRow != null)
			{
				_logToggleRow.IsVisible = wanted;
			}
			if (!wanted)
			{
				_logAnimToken++;
				_logExpanded = false;
				try
				{
					LogBox.CancelAnimations();
					LogBox.Opacity = 1.0;
					LogBox.TranslationY = 0.0;
				}
				catch
				{
				}
				if (_logChevron != null)
				{
					_logChevron.Rotation = 0;
				}
			}
			UpdateLogToggleSemantics();
			// 折叠态：面板先不显示，等用户点「运行日志 ›」再展开。
			LogBox.IsVisible = wanted && _logExpanded;
		}
		catch
		{
		}
		finally
		{
			_logSync = false;
		}
	}

	private async void ShowLogPanelAnimated()
	{
		int token = ++_logAnimToken;
		try
		{
			_logSync = true;
			LogBox.CancelAnimations();
			LogBox.IsVisible = true;
			if (!SpringMotion.IsReducedMotion())
			{
				LogBox.Opacity = 0.0;
				LogBox.TranslationY = -8.0;
				LogBox.Scale = 0.985;
				await Task.WhenAll(
					LogBox.FadeTo(1.0, 190u, SpringMotion.EaseOutQuart),
					LogBox.TranslateTo(0.0, 0.0, 240u, SpringMotion.SpringOut),
					LogBox.ScaleTo(1.0, 240u, SpringMotion.SpringOut));
			}
		}
		catch
		{
		}
		finally
		{
			if (token == _logAnimToken)
			{
				try
				{
					LogBox.Opacity = 1.0;
					LogBox.TranslationY = 0.0;
					LogBox.Scale = 1.0;
				}
				catch
				{
				}
				_logSync = false;
			}
		}
	}

	private async void HideLogPanelAnimated()
	{
		int token = ++_logAnimToken;
		try
		{
			_logSync = true;
			LogBox.CancelAnimations();
			if (!SpringMotion.IsReducedMotion())
			{
				await LogBox.FadeTo(0.0, 140u, Easing.CubicOut);
			}
		}
		catch
		{
		}
		finally
		{
			if (token == _logAnimToken)
			{
				try
				{
					LogBox.IsVisible = false;
					LogBox.Opacity = 1.0;
					LogBox.TranslationY = 0.0;
					LogBox.Scale = 1.0;
				}
				catch
				{
				}
				_logSync = false;
			}
		}
	}

	/// <summary>「更多增强参数 ›」折叠区：物理弹簧柔和展开/收起（首屏只留 3 条滑杆）。</summary>
	private void ToggleMoreParams_Tapped(object sender, TappedEventArgs e)
	{
		_moreParamsExpanded = !_moreParamsExpanded;
		try
		{
			if (_moreParamsChevron != null)
			{
				if (SpringMotion.IsReducedMotion())
				{
					_moreParamsChevron.Rotation = (_moreParamsExpanded ? 90 : 0);
				}
				else
				{
					_ = _moreParamsChevron.RotateTo(_moreParamsExpanded ? 90.0 : 0.0, 200u, SpringMotion.SpringSnappy);
				}
			}
		}
		catch
		{
		}
		UpdateMoreToggleSemantics();
		if (_moreParamsExpanded)
		{
			ShowMoreParamsAnimated();
		}
		else
		{
			HideMoreParamsAnimated();
		}
	}

	private async void ShowMoreParamsAnimated()
	{
		int token = ++_moreAnimToken;
		try
		{
			if (_moreParamsPanel == null)
			{
				return;
			}
			_moreParamsPanel.CancelAnimations();
			_moreParamsPanel.IsVisible = true;
			if (!SpringMotion.IsReducedMotion())
			{
				_moreParamsPanel.Opacity = 0.0;
				_moreParamsPanel.TranslationY = -8.0;
				_moreParamsPanel.Scale = 0.985;
				await Task.WhenAll(
					_moreParamsPanel.FadeTo(1.0, 190u, SpringMotion.EaseOutQuart),
					_moreParamsPanel.TranslateTo(0.0, 0.0, 240u, SpringMotion.SpringOut),
					_moreParamsPanel.ScaleTo(1.0, 240u, SpringMotion.SpringOut));
			}
		}
		catch
		{
		}
		finally
		{
			if (token == _moreAnimToken && _moreParamsPanel != null)
			{
				try
				{
					_moreParamsPanel.Opacity = 1.0;
					_moreParamsPanel.TranslationY = 0.0;
					_moreParamsPanel.Scale = 1.0;
				}
				catch
				{
				}
			}
		}
	}

	private async void HideMoreParamsAnimated()
	{
		int token = ++_moreAnimToken;
		try
		{
			if (_moreParamsPanel == null)
			{
				return;
			}
			_moreParamsPanel.CancelAnimations();
			if (!SpringMotion.IsReducedMotion())
			{
				await _moreParamsPanel.FadeTo(0.0, 140u, Easing.CubicOut);
			}
		}
		catch
		{
		}
		finally
		{
			if (token == _moreAnimToken && _moreParamsPanel != null)
			{
				try
				{
					_moreParamsPanel.IsVisible = false;
					_moreParamsPanel.Opacity = 1.0;
					_moreParamsPanel.TranslationY = 0.0;
					_moreParamsPanel.Scale = 1.0;
				}
				catch
				{
				}
			}
		}
	}

	/// <summary>弹层弹簧浮现。</summary>
	private static void ShowOverlayFadeIn(VisualElement overlay)
	{
		if (overlay == null)
		{
			return;
		}
		VisualElement? card = null;
		if (overlay is Grid g && g.Children.Count > 0 && g.Children[0] is VisualElement child)
		{
			card = child;
		}
		SpringMotion.ShowOverlaySpring(overlay, card);
	}

	/// <summary>优先取全局样式字典里的 V2 key（BtnPrimary 等），取不到就用 DesignV2 工厂兜底。</summary>
	private static Style TryStyle(string key)
	{
		try
		{
			ResourceDictionary resources = Application.Current?.Resources;
			if (resources != null && resources.TryGetValue(key, out object value) && value is Style style)
			{
				return style;
			}
		}
		catch
		{
		}
		return null;
	}

	/// <summary>把任意 Border 卡片升级为 Design V2 大圆角双主题动态卡片（r18 + 1dp 柔边 + 浅色微投影）。</summary>
	private static void DressAsDv2Card(Border card)
	{
		if (card == null)
		{
			return;
		}
		DesignV2.BindCardTheme(card, 18.0);
		card.Padding = new Thickness(DesignV2.CardInset, DesignV2.Space16);
	}

	/// <summary>卡片分组标题：13sp Bold + TextSecondary，与卡片左右边缘对齐。</summary>
	private static Label MakeCardTitle(string text)
	{
		Label lbl = new Label
		{
			Text = text,
			FontSize = 13.0,
			FontAttributes = FontAttributes.Bold,
			Margin = new Thickness(0.0)
		};
		DesignV2.BindText(lbl, "TextSecondary");
		return lbl;
	}

	/// <summary>卡外分组标题：复用 DesignV2 统一分组头，左侧与卡片边缘对齐。</summary>
	private static Label MakeSectionHeader(string text)
	{
		return DesignV2.CreateSectionHeader(text, 0.0);
	}

	/// <summary>段落标题：统一 13sp 半粗体 TextSecondary，卡内清爽不抢视觉。</summary>
	private static void ApplySectionLabel(Label label)
	{
		if (label == null)
		{
			return;
		}
		label.FontSize = 13.0;
		label.FontAttributes = FontAttributes.Bold;
		label.HorizontalOptions = LayoutOptions.Start;
		label.HorizontalTextAlignment = TextAlignment.Start;
		label.Margin = new Thickness(0.0);
		DesignV2.BindText(label, "TextSecondary");
	}

	[GeneratedCode("Microsoft.Maui.Controls.SourceGen", "1.0.0.0")]
	[MemberNotNull("PickBtn")]
	[MemberNotNull("ListCard")]
	[MemberNotNull("Placeholder")]
	[MemberNotNull("ImageList")]
	[MemberNotNull("Busy")]
	[MemberNotNull("ParamScroll")]
	[MemberNotNull("ModelPills")]
	[MemberNotNull("ScalePills")]
	[MemberNotNull("DenoisePills")]
	[MemberNotNull("ClaritySlider")]
	[MemberNotNull("SharpenSlider")]
	[MemberNotNull("UnsharpSlider")]
	[MemberNotNull("DehazeSlider")]
	[MemberNotNull("DetailSlider")]
	[MemberNotNull("DeblurSlider")]
	[MemberNotNull("FmtPills")]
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
		StaticResourceExtension staticResourceExtension2 = new StaticResourceExtension();
		Image image = new Image();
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
		PillGroup pillGroup = new PillGroup();
		StaticResourceExtension staticResourceExtension11 = new StaticResourceExtension();
		Label label4 = new Label();
		PillGroup pillGroup2 = new PillGroup();
		VerticalStackLayout verticalStackLayout3 = new VerticalStackLayout();
		Border border2 = new Border();
		StaticResourceExtension staticResourceExtension12 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension13 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension14 = new StaticResourceExtension();
		Label label5 = new Label();
		PillGroup pillGroup3 = new PillGroup();
		VerticalStackLayout verticalStackLayout4 = new VerticalStackLayout();
		Border border3 = new Border();
		StaticResourceExtension staticResourceExtension15 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension16 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension17 = new StaticResourceExtension();
		Label label6 = new Label();
		SlideRow slideRow = new SlideRow();
		SlideRow slideRow2 = new SlideRow();
		SlideRow slideRow3 = new SlideRow();
		SlideRow slideRow4 = new SlideRow();
		SlideRow slideRow5 = new SlideRow();
		SlideRow slideRow6 = new SlideRow();
		VerticalStackLayout verticalStackLayout5 = new VerticalStackLayout();
		Border border4 = new Border();
		StaticResourceExtension staticResourceExtension18 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension19 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension20 = new StaticResourceExtension();
		Label label7 = new Label();
		PillGroup pillGroup4 = new PillGroup();
		Grid grid2 = new Grid();
		Border border5 = new Border();
		StaticResourceExtension staticResourceExtension21 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension22 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension23 = new StaticResourceExtension();
		Label label8 = new Label();
		ScrollView scrollView = new ScrollView();
		Border border6 = new Border();
		BoxView boxView = new BoxView();
		VerticalStackLayout verticalStackLayout6 = new VerticalStackLayout();
		ScrollView scrollView2 = new ScrollView();
		StaticResourceExtension staticResourceExtension24 = new StaticResourceExtension();
		Button button2 = new Button();
		StaticResourceExtension staticResourceExtension25 = new StaticResourceExtension();
		Label label9 = new Label();
		VerticalStackLayout verticalStackLayout7 = new VerticalStackLayout();
		StaticResourceExtension staticResourceExtension26 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension27 = new StaticResourceExtension();
		ProgressBar progressBar = new ProgressBar();
		StaticResourceExtension staticResourceExtension28 = new StaticResourceExtension();
		Label label10 = new Label();
		VerticalStackLayout verticalStackLayout8 = new VerticalStackLayout();
		StaticResourceExtension staticResourceExtension29 = new StaticResourceExtension();
		Button button3 = new Button();
		StaticResourceExtension staticResourceExtension30 = new StaticResourceExtension();
		Button button4 = new Button();
		Grid grid3 = new Grid();
		VerticalStackLayout verticalStackLayout9 = new VerticalStackLayout();
		StaticResourceExtension staticResourceExtension31 = new StaticResourceExtension();
		TapGestureRecognizer tapGestureRecognizer2 = new TapGestureRecognizer();
		StaticResourceExtension staticResourceExtension32 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension33 = new StaticResourceExtension();
		Label label11 = new Label();
		StaticResourceExtension staticResourceExtension34 = new StaticResourceExtension();
		Label label12 = new Label();
		StaticResourceExtension staticResourceExtension35 = new StaticResourceExtension();
		Button button5 = new Button();
		StaticResourceExtension staticResourceExtension36 = new StaticResourceExtension();
		Button button6 = new Button();
		Grid grid4 = new Grid();
		VerticalStackLayout verticalStackLayout10 = new VerticalStackLayout();
		Border border7 = new Border();
		Grid grid5 = new Grid();
		StaticResourceExtension staticResourceExtension37 = new StaticResourceExtension();
		TapGestureRecognizer tapGestureRecognizer3 = new TapGestureRecognizer();
		StaticResourceExtension staticResourceExtension38 = new StaticResourceExtension();
		StaticResourceExtension staticResourceExtension39 = new StaticResourceExtension();
		Label label13 = new Label();
		StaticResourceExtension staticResourceExtension40 = new StaticResourceExtension();
		Label label14 = new Label();
		StaticResourceExtension staticResourceExtension41 = new StaticResourceExtension();
		Button button7 = new Button();
		VerticalStackLayout verticalStackLayout11 = new VerticalStackLayout();
		Border border8 = new Border();
		Grid grid6 = new Grid();
		Grid grid7 = new Grid();
		UpscalePage upscalePage;
		NameScope nameScope = (NameScope)(NameScope.GetNameScope(upscalePage = this) ?? new NameScope());
		NameScope.SetNameScope(upscalePage, nameScope);
		grid7.transientNamescope = nameScope;
		verticalStackLayout.transientNamescope = nameScope;
		horizontalStackLayout.transientNamescope = nameScope;
		image.transientNamescope = nameScope;
		label.transientNamescope = nameScope;
		button.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("PickBtn", (object)button);
		if (button.StyleId == null)
		{
			button.StyleId = "PickBtn";
		}
		border.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ListCard", (object)border);
		if (border.StyleId == null)
		{
			border.StyleId = "ListCard";
		}
		grid.transientNamescope = nameScope;
		verticalStackLayout2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("Placeholder", (object)verticalStackLayout2);
		if (verticalStackLayout2.StyleId == null)
		{
			verticalStackLayout2.StyleId = "Placeholder";
		}
		label2.transientNamescope = nameScope;
		collectionView.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ImageList", (object)collectionView);
		if (collectionView.StyleId == null)
		{
			collectionView.StyleId = "ImageList";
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
		verticalStackLayout6.transientNamescope = nameScope;
		border2.transientNamescope = nameScope;
		verticalStackLayout3.transientNamescope = nameScope;
		label3.transientNamescope = nameScope;
		pillGroup.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ModelPills", (object)pillGroup);
		if (pillGroup.StyleId == null)
		{
			pillGroup.StyleId = "ModelPills";
		}
		label4.transientNamescope = nameScope;
		pillGroup2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ScalePills", (object)pillGroup2);
		if (pillGroup2.StyleId == null)
		{
			pillGroup2.StyleId = "ScalePills";
		}
		border3.transientNamescope = nameScope;
		verticalStackLayout4.transientNamescope = nameScope;
		label5.transientNamescope = nameScope;
		pillGroup3.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DenoisePills", (object)pillGroup3);
		if (pillGroup3.StyleId == null)
		{
			pillGroup3.StyleId = "DenoisePills";
		}
		border4.transientNamescope = nameScope;
		verticalStackLayout5.transientNamescope = nameScope;
		label6.transientNamescope = nameScope;
		slideRow.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ClaritySlider", (object)slideRow);
		if (slideRow.StyleId == null)
		{
			slideRow.StyleId = "ClaritySlider";
		}
		slideRow2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("SharpenSlider", (object)slideRow2);
		if (slideRow2.StyleId == null)
		{
			slideRow2.StyleId = "SharpenSlider";
		}
		slideRow3.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("UnsharpSlider", (object)slideRow3);
		if (slideRow3.StyleId == null)
		{
			slideRow3.StyleId = "UnsharpSlider";
		}
		slideRow4.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DehazeSlider", (object)slideRow4);
		if (slideRow4.StyleId == null)
		{
			slideRow4.StyleId = "DehazeSlider";
		}
		slideRow5.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DetailSlider", (object)slideRow5);
		if (slideRow5.StyleId == null)
		{
			slideRow5.StyleId = "DetailSlider";
		}
		slideRow6.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("DeblurSlider", (object)slideRow6);
		if (slideRow6.StyleId == null)
		{
			slideRow6.StyleId = "DeblurSlider";
		}
		border5.transientNamescope = nameScope;
		grid2.transientNamescope = nameScope;
		label7.transientNamescope = nameScope;
		pillGroup4.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("FmtPills", (object)pillGroup4);
		if (pillGroup4.StyleId == null)
		{
			pillGroup4.StyleId = "FmtPills";
		}
		border6.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LogBox", (object)border6);
		if (border6.StyleId == null)
		{
			border6.StyleId = "LogBox";
		}
		scrollView.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LogScroll", (object)scrollView);
		if (scrollView.StyleId == null)
		{
			scrollView.StyleId = "LogScroll";
		}
		label8.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LogLabel", (object)label8);
		if (label8.StyleId == null)
		{
			label8.StyleId = "LogLabel";
		}
		boxView.transientNamescope = nameScope;
		verticalStackLayout7.transientNamescope = nameScope;
		button2.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("RunBtn", (object)button2);
		if (button2.StyleId == null)
		{
			button2.StyleId = "RunBtn";
		}
		label9.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("LockHint", (object)label9);
		if (label9.StyleId == null)
		{
			label9.StyleId = "LockHint";
		}
		verticalStackLayout9.transientNamescope = nameScope;
		verticalStackLayout8.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("StatusBox", (object)verticalStackLayout8);
		if (verticalStackLayout8.StyleId == null)
		{
			verticalStackLayout8.StyleId = "StatusBox";
		}
		progressBar.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ProgBar", (object)progressBar);
		if (progressBar.StyleId == null)
		{
			progressBar.StyleId = "ProgBar";
		}
		label10.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("Status", (object)label10);
		if (label10.StyleId == null)
		{
			label10.StyleId = "Status";
		}
		grid3.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("RunCtlBar", (object)grid3);
		if (grid3.StyleId == null)
		{
			grid3.StyleId = "RunCtlBar";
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
		grid5.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("StopOverlay", (object)grid5);
		if (grid5.StyleId == null)
		{
			grid5.StyleId = "StopOverlay";
		}
		tapGestureRecognizer2.transientNamescope = nameScope;
		border7.transientNamescope = nameScope;
		verticalStackLayout10.transientNamescope = nameScope;
		label11.transientNamescope = nameScope;
		label12.transientNamescope = nameScope;
		grid4.transientNamescope = nameScope;
		button5.transientNamescope = nameScope;
		button6.transientNamescope = nameScope;
		grid6.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultOverlay", (object)grid6);
		if (grid6.StyleId == null)
		{
			grid6.StyleId = "ResultOverlay";
		}
		tapGestureRecognizer3.transientNamescope = nameScope;
		border8.transientNamescope = nameScope;
		verticalStackLayout11.transientNamescope = nameScope;
		label13.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultTitle", (object)label13);
		if (label13.StyleId == null)
		{
			label13.StyleId = "ResultTitle";
		}
		label14.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultMsg", (object)label14);
		if (label14.StyleId == null)
		{
			label14.StyleId = "ResultMsg";
		}
		button7.transientNamescope = nameScope;
		((INameScope)nameScope).RegisterName("ResultOkBtn", (object)button7);
		if (button7.StyleId == null)
		{
			button7.StyleId = "ResultOkBtn";
		}
		PickBtn = button;
		ListCard = border;
		Placeholder = verticalStackLayout2;
		ImageList = collectionView;
		Busy = activityIndicator;
		ParamScroll = scrollView2;
		ModelPills = pillGroup;
		ScalePills = pillGroup2;
		DenoisePills = pillGroup3;
		ClaritySlider = slideRow;
		SharpenSlider = slideRow2;
		UnsharpSlider = slideRow3;
		DehazeSlider = slideRow4;
		DetailSlider = slideRow5;
		DeblurSlider = slideRow6;
		FmtPills = pillGroup4;
		LogBox = border6;
		LogScroll = scrollView;
		LogLabel = label8;
		RunBtn = button2;
		LockHint = label9;
		StatusBox = verticalStackLayout8;
		ProgBar = progressBar;
		Status = label10;
		RunCtlBar = grid3;
		PauseBtn = button3;
		CancelBtn = button4;
		StopOverlay = grid5;
		ResultOverlay = grid6;
		ResultTitle = label13;
		ResultMsg = label14;
		ResultOkBtn = button7;
		upscalePage.SetValue(Page.TitleProperty, "图片放大");
		staticResourceExtension.Key = "AppBg";
		XamlServiceProvider xamlServiceProvider = new XamlServiceProvider();
		Type? typeFromHandle = typeof(IProvideValueTarget);
		object[] array = new object[0 + 1];
		array[0] = upscalePage;
		object service;
		xamlServiceProvider.Add(typeFromHandle, service = new SimpleValueTargetProvider(array, VisualElement.BackgroundColorProperty, new NameScope[2] { nameScope, nameScope }, notused: false));
		xamlServiceProvider.Add(typeof(IReferenceProvider), service);
		Type? typeFromHandle2 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver = new XmlNamespaceResolver();
		xmlNamespaceResolver.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider.Add(typeFromHandle2, new XamlTypeResolver(xmlNamespaceResolver, typeof(UpscalePage).Assembly));
		xamlServiceProvider.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(7, 14)));
		object obj = ((IMarkupExtension)staticResourceExtension).ProvideValue((IServiceProvider)xamlServiceProvider);
		upscalePage.SetValue(VisualElement.BackgroundColorProperty, (obj == null || !typeof(BindingBase).IsAssignableFrom(obj.GetType())) ? obj : obj);
		upscalePage.SetValue(Shell.NavBarIsVisibleProperty, false);
		grid7.SetValue(Grid.RowDefinitionsProperty, new RowDefinitionCollection(new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)));
		grid7.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(16.0, 10.0, 16.0, 0.0));
		grid7.SetValue(Grid.RowSpacingProperty, 10.0);
		staticResourceExtension2.Key = "AppBg";
		XamlServiceProvider xamlServiceProvider2 = new XamlServiceProvider();
		Type? typeFromHandle3 = typeof(IProvideValueTarget);
		object[] array2 = new object[0 + 2];
		array2[0] = grid7;
		array2[1] = upscalePage;
		object service2;
		xamlServiceProvider2.Add(typeFromHandle3, service2 = new SimpleValueTargetProvider(array2, VisualElement.BackgroundColorProperty, new NameScope[3] { nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider2.Add(typeof(IReferenceProvider), service2);
		Type? typeFromHandle4 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver2 = new XmlNamespaceResolver();
		xmlNamespaceResolver2.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver2.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver2.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider2.Add(typeFromHandle4, new XamlTypeResolver(xmlNamespaceResolver2, typeof(UpscalePage).Assembly));
		xamlServiceProvider2.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(11, 11)));
		object obj2 = ((IMarkupExtension)staticResourceExtension2).ProvideValue((IServiceProvider)xamlServiceProvider2);
		grid7.SetValue(VisualElement.BackgroundColorProperty, (obj2 == null || !typeof(BindingBase).IsAssignableFrom(obj2.GetType())) ? obj2 : obj2);
		verticalStackLayout.SetValue(Grid.RowProperty, 0);
		verticalStackLayout.SetValue(StackBase.SpacingProperty, 8.0);
		BrandHeader.Configure(horizontalStackLayout, image, label, upscalePage);
		verticalStackLayout.Children.Add(horizontalStackLayout);
		button.SetValue(Button.TextProperty, "选择照片");
		staticResourceExtension3.Key = "CardBtn";
		XamlServiceProvider xamlServiceProvider3 = new XamlServiceProvider();
		Type? typeFromHandle5 = typeof(IProvideValueTarget);
		object[] array3 = new object[0 + 4];
		array3[0] = button;
		array3[1] = verticalStackLayout;
		array3[2] = grid7;
		array3[3] = upscalePage;
		object service3;
		xamlServiceProvider3.Add(typeFromHandle5, service3 = new SimpleValueTargetProvider(array3, VisualElement.StyleProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider3.Add(typeof(IReferenceProvider), service3);
		Type? typeFromHandle6 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver3 = new XmlNamespaceResolver();
		xmlNamespaceResolver3.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver3.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver3.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider3.Add(typeFromHandle6, new XamlTypeResolver(xmlNamespaceResolver3, typeof(UpscalePage).Assembly));
		xamlServiceProvider3.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(24, 55)));
		object obj3 = ((IMarkupExtension)staticResourceExtension3).ProvideValue((IServiceProvider)xamlServiceProvider3);
		button.SetValue(VisualElement.StyleProperty, (obj3 == null || !typeof(BindingBase).IsAssignableFrom(obj3.GetType())) ? obj3 : obj3);
		button.Clicked += upscalePage.PickBtn_Clicked;
		verticalStackLayout.Children.Add(button);
		grid7.Children.Add(verticalStackLayout);
		border.SetValue(Grid.RowProperty, 1);
		border.SetValue(VisualElement.HeightRequestProperty, 150.0);
		staticResourceExtension4.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider4 = new XamlServiceProvider();
		Type? typeFromHandle7 = typeof(IProvideValueTarget);
		object[] array4 = new object[0 + 3];
		array4[0] = border;
		array4[1] = grid7;
		array4[2] = upscalePage;
		object service4;
		xamlServiceProvider4.Add(typeFromHandle7, service4 = new SimpleValueTargetProvider(array4, Border.StrokeProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider4.Add(typeof(IReferenceProvider), service4);
		Type? typeFromHandle8 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver4 = new XmlNamespaceResolver();
		xmlNamespaceResolver4.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver4.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver4.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider4.Add(typeFromHandle8, new XamlTypeResolver(xmlNamespaceResolver4, typeof(UpscalePage).Assembly));
		xamlServiceProvider4.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(31, 17)));
		object obj4 = ((IMarkupExtension)staticResourceExtension4).ProvideValue((IServiceProvider)xamlServiceProvider4);
		border.SetValue(Border.StrokeProperty, (obj4 == null || !typeof(BindingBase).IsAssignableFrom(obj4.GetType())) ? obj4 : obj4);
		staticResourceExtension5.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider5 = new XamlServiceProvider();
		Type? typeFromHandle9 = typeof(IProvideValueTarget);
		object[] array5 = new object[0 + 3];
		array5[0] = border;
		array5[1] = grid7;
		array5[2] = upscalePage;
		object service5;
		xamlServiceProvider5.Add(typeFromHandle9, service5 = new SimpleValueTargetProvider(array5, VisualElement.BackgroundColorProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider5.Add(typeof(IReferenceProvider), service5);
		Type? typeFromHandle10 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver5 = new XmlNamespaceResolver();
		xmlNamespaceResolver5.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver5.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver5.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider5.Add(typeFromHandle10, new XamlTypeResolver(xmlNamespaceResolver5, typeof(UpscalePage).Assembly));
		xamlServiceProvider5.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(31, 54)));
		object obj5 = ((IMarkupExtension)staticResourceExtension5).ProvideValue((IServiceProvider)xamlServiceProvider5);
		border.SetValue(VisualElement.BackgroundColorProperty, (obj5 == null || !typeof(BindingBase).IsAssignableFrom(obj5.GetType())) ? obj5 : obj5);
		border.SetValue(Border.StrokeThicknessProperty, 1.0);
		border.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		verticalStackLayout2.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		verticalStackLayout2.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
		verticalStackLayout2.SetValue(StackBase.SpacingProperty, 8.0);
		label2.SetValue(Label.TextProperty, "请选择一张或多张照片\n批量处理");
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
		array6[4] = grid7;
		array6[5] = upscalePage;
		object service6;
		xamlServiceProvider6.Add(typeFromHandle11, service6 = new SimpleValueTargetProvider(array6, Label.TextColorProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider6.Add(typeof(IReferenceProvider), service6);
		Type? typeFromHandle12 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver6 = new XmlNamespaceResolver();
		xmlNamespaceResolver6.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver6.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver6.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider6.Add(typeFromHandle12, new XamlTypeResolver(xmlNamespaceResolver6, typeof(UpscalePage).Assembly));
		xamlServiceProvider6.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(36, 61)));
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
		NameScope _scope8 = nameScope;
		NameScope _scope9 = nameScope;
		NameScope _scope10 = nameScope;
		NameScope _scope11 = nameScope;
		NameScope _scope12 = nameScope;
		NameScope _scope13 = nameScope;
		NameScope _scope14 = nameScope;
		NameScope _scope15 = nameScope;
		NameScope _scope16 = nameScope;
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
		object[] array7 = new object[0 + 6];
		array7[0] = dataTemplate;
		array7[1] = collectionView;
		array7[2] = grid;
		array7[3] = border;
		array7[4] = grid7;
		array7[5] = upscalePage;
		object[] parentValues = array7;
		UpscalePage root = upscalePage;
		dataTemplate.LoadTemplate = delegate
		{
			NameScope nameScope2 = _scope0;
			NameScope nameScope3 = _scope1;
			NameScope nameScope4 = _scope2;
			NameScope nameScope5 = _scope3;
			NameScope nameScope6 = _scope4;
			NameScope nameScope7 = _scope5;
			NameScope nameScope8 = _scope6;
			NameScope nameScope9 = _scope7;
			NameScope nameScope10 = _scope8;
			NameScope nameScope11 = _scope9;
			NameScope nameScope12 = _scope10;
			NameScope nameScope13 = _scope11;
			NameScope nameScope14 = _scope12;
			NameScope nameScope15 = _scope13;
			NameScope nameScope16 = _scope14;
			NameScope nameScope17 = _scope15;
			NameScope nameScope18 = _scope16;
			NameScope nameScope19 = _scope17;
			NameScope nameScope20 = _scope18;
			NameScope nameScope21 = _scope19;
			NameScope nameScope22 = _scope20;
			NameScope nameScope23 = _scope21;
			NameScope nameScope24 = _scope22;
			NameScope nameScope25 = _scope23;
			NameScope nameScope26 = _scope24;
			NameScope nameScope27 = _scope25;
			NameScope nameScope28 = _scope26;
			NameScope nameScope29 = _scope27;
			NameScope nameScope30 = _scope28;
			NameScope nameScope31 = _scope29;
			NameScope nameScope32 = _scope30;
			NameScope nameScope33 = _scope31;
			NameScope nameScope34 = _scope32;
			NameScope nameScope35 = _scope33;
			NameScope nameScope36 = _scope34;
			NameScope nameScope37 = _scope35;
			NameScope nameScope38 = _scope36;
			NameScope nameScope39 = _scope37;
			NameScope nameScope40 = _scope38;
			NameScope nameScope41 = _scope39;
			NameScope nameScope42 = _scope40;
			NameScope nameScope43 = _scope41;
			NameScope nameScope44 = _scope42;
			NameScope nameScope45 = _scope43;
			NameScope nameScope46 = _scope44;
			NameScope nameScope47 = _scope45;
			NameScope nameScope48 = _scope46;
			NameScope nameScope49 = _scope47;
			NameScope nameScope50 = _scope48;
			NameScope nameScope51 = _scope49;
			NameScope nameScope52 = _scope50;
			NameScope nameScope53 = _scope51;
			NameScope nameScope54 = _scope52;
			NameScope nameScope55 = _scope53;
			NameScope nameScope56 = _scope54;
			NameScope nameScope57 = _scope55;
			NameScope nameScope58 = _scope56;
			NameScope nameScope59 = _scope57;
			NameScope nameScope60 = _scope58;
			NameScope nameScope61 = _scope59;
			NameScope nameScope62 = _scope60;
			NameScope nameScope63 = _scope61;
			NameScope nameScope64 = _scope62;
			NameScope nameScope65 = _scope63;
			NameScope nameScope66 = _scope64;
			NameScope nameScope67 = _scope65;
			NameScope nameScope68 = _scope66;
			NameScope nameScope69 = _scope67;
			NameScope nameScope70 = _scope68;
			NameScope nameScope71 = _scope69;
			NameScope nameScope72 = _scope70;
			NameScope nameScope73 = _scope71;
			NameScope nameScope74 = _scope72;
			NameScope nameScope75 = _scope73;
			NameScope nameScope76 = _scope74;
			NameScope nameScope77 = _scope75;
			NameScope nameScope78 = _scope76;
			NameScope nameScope79 = _scope77;
			NameScope nameScope80 = _scope78;
			NameScope nameScope81 = _scope79;
			NameScope nameScope82 = _scope80;
			NameScope nameScope83 = _scope81;
			NameScope nameScope84 = _scope82;
			NameScope nameScope85 = _scope83;
			NameScope nameScope86 = _scope84;
			NameScope nameScope87 = _scope85;
			NameScope nameScope88 = _scope86;
			NameScope nameScope89 = _scope87;
			NameScope nameScope90 = _scope88;
			NameScope nameScope91 = _scope89;
			NameScope nameScope92 = _scope90;
			NameScope nameScope93 = _scope91;
			NameScope nameScope94 = _scope92;
			NameScope nameScope95 = _scope93;
			NameScope nameScope96 = _scope94;
			NameScope nameScope97 = _scope95;
			NameScope nameScope98 = _scope96;
			NameScope nameScope99 = _scope97;
			NameScope nameScope100 = _scope98;
			NameScope nameScope101 = _scope99;
			NameScope nameScope102 = _scope100;
			NameScope nameScope103 = _scope101;
			NameScope nameScope104 = _scope102;
			NameScope nameScope105 = _scope103;
			NameScope nameScope106 = _scope104;
			NameScope nameScope107 = _scope105;
			NameScope nameScope108 = _scope106;
			NameScope nameScope109 = _scope107;
			NameScope nameScope110 = _scope108;
			NameScope nameScope111 = _scope109;
			NameScope nameScope112 = _scope110;
			NameScope nameScope113 = _scope111;
			NameScope nameScope114 = _scope112;
			NameScope nameScope115 = _scope113;
			NameScope nameScope116 = _scope114;
			NameScope nameScope117 = _scope115;
			NameScope nameScope118 = _scope116;
			NameScope nameScope119 = _scope117;
			NameScope nameScope120 = _scope118;
			NameScope nameScope121 = _scope119;
			NameScope nameScope122 = _scope120;
			NameScope nameScope123 = _scope121;
			NameScope nameScope124 = _scope122;
			NameScope nameScope125 = _scope123;
			NameScope nameScope126 = _scope124;
			NameScope nameScope127 = _scope125;
			NameScope nameScope128 = _scope126;
			NameScope nameScope129 = _scope127;
			NameScope nameScope130 = _scope128;
			NameScope nameScope131 = _scope129;
			NameScope nameScope132 = _scope130;
			NameScope nameScope133 = _scope131;
			NameScope nameScope134 = _scope132;
			NameScope nameScope135 = _scope133;
			NameScope nameScope136 = _scope134;
			NameScope nameScope137 = _scope135;
			NameScope nameScope138 = _scope136;
			NameScope nameScope139 = _scope137;
			NameScope nameScope140 = _scope138;
			NameScope nameScope141 = _scope139;
			NameScope nameScope142 = _scope140;
			NameScope nameScope143 = _scope141;
			NameScope nameScope144 = _scope142;
			NameScope nameScope145 = _scope143;
			NameScope nameScope146 = _scope144;
			NameScope nameScope147 = _scope145;
			NameScope nameScope148 = _scope146;
			NameScope nameScope149 = _scope147;
			NameScope nameScope150 = _scope148;
			NameScope nameScope151 = _scope149;
			NameScope nameScope152 = _scope150;
			NameScope nameScope153 = _scope151;
			NameScope nameScope154 = _scope152;
			NameScope nameScope155 = _scope153;
			NameScope nameScope156 = _scope154;
			NameScope nameScope157 = _scope155;
			NameScope nameScope158 = _scope156;
			NameScope nameScope159 = _scope157;
			NameScope nameScope160 = _scope158;
			NameScope nameScope161 = _scope159;
			NameScope nameScope162 = _scope160;
			NameScope nameScope163 = _scope161;
			NameScope nameScope164 = _scope162;
			NameScope nameScope165 = _scope163;
			NameScope nameScope166 = _scope164;
			NameScope nameScope167 = _scope165;
			NameScope nameScope168 = _scope166;
			NameScope nameScope169 = _scope167;
			NameScope nameScope170 = _scope168;
			NameScope nameScope171 = _scope169;
			NameScope nameScope172 = _scope170;
			NameScope nameScope173 = _scope171;
			NameScope nameScope174 = _scope172;
			NameScope nameScope175 = _scope173;
			NameScope nameScope176 = _scope174;
			NameScope nameScope177 = _scope175;
			NameScope nameScope178 = _scope176;
			NameScope nameScope179 = _scope177;
			NameScope nameScope180 = _scope178;
			NameScope nameScope181 = _scope179;
			NameScope nameScope182 = _scope180;
			NameScope nameScope183 = _scope181;
			NameScope nameScope184 = _scope182;
			NameScope nameScope185 = _scope183;
			NameScope nameScope186 = _scope184;
			NameScope nameScope187 = _scope185;
			NameScope nameScope188 = _scope186;
			NameScope nameScope189 = _scope187;
			NameScope nameScope190 = _scope188;
			NameScope nameScope191 = _scope189;
			NameScope nameScope192 = _scope190;
			NameScope nameScope193 = _scope191;
			NameScope nameScope194 = _scope192;
			NameScope nameScope195 = _scope193;
			NameScope nameScope196 = _scope194;
			NameScope nameScope197 = _scope195;
			NameScope nameScope198 = _scope196;
			NameScope nameScope199 = _scope197;
			NameScope nameScope200 = _scope198;
			NameScope nameScope201 = _scope199;
			NameScope nameScope202 = _scope200;
			NameScope nameScope203 = _scope201;
			NameScope nameScope204 = _scope202;
			NameScope nameScope205 = _scope203;
			NameScope nameScope206 = _scope204;
			NameScope nameScope207 = _scope205;
			NameScope nameScope208 = _scope206;
			NameScope nameScope209 = _scope207;
			NameScope nameScope210 = _scope208;
			NameScope nameScope211 = _scope209;
			NameScope nameScope212 = _scope210;
			NameScope nameScope213 = _scope211;
			NameScope nameScope214 = _scope212;
			NameScope nameScope215 = _scope213;
			NameScope nameScope216 = _scope214;
			NameScope nameScope217 = _scope215;
			NameScope nameScope218 = _scope216;
			NameScope nameScope219 = _scope217;
			NameScope nameScope220 = _scope218;
			NameScope nameScope221 = _scope219;
			NameScope nameScope222 = _scope220;
			NameScope nameScope223 = _scope221;
			NameScope nameScope224 = _scope222;
			NameScope nameScope225 = _scope223;
			NameScope nameScope226 = _scope224;
			NameScope nameScope227 = _scope225;
			NameScope nameScope228 = _scope226;
			NameScope nameScope229 = _scope227;
			NameScope nameScope230 = _scope228;
			NameScope nameScope231 = _scope229;
			NameScope nameScope232 = _scope230;
			NameScope nameScope233 = _scope231;
			NameScope nameScope234 = _scope232;
			NameScope nameScope235 = _scope233;
			NameScope nameScope236 = _scope234;
			NameScope nameScope237 = _scope235;
			NameScope nameScope238 = _scope236;
			NameScope nameScope239 = _scope237;
			NameScope nameScope240 = _scope238;
			NameScope nameScope241 = _scope239;
			NameScope nameScope242 = _scope240;
			NameScope nameScope243 = _scope241;
			NameScope nameScope244 = _scope242;
			NameScope nameScope245 = _scope243;
			NameScope nameScope246 = _scope244;
			NameScope nameScope247 = _scope245;
			NameScope nameScope248 = _scope246;
			NameScope nameScope249 = _scope247;
			NameScope nameScope250 = _scope248;
			NameScope nameScope251 = _scope249;
			NameScope nameScope252 = _scope250;
			NameScope nameScope253 = _scope251;
			NameScope nameScope254 = _scope252;
			NameScope nameScope255 = _scope253;
			NameScope nameScope256 = _scope254;
			NameScope nameScope257 = _scope255;
			NameScope nameScope258 = _scope256;
			NameScope nameScope259 = _scope257;
			NameScope nameScope260 = _scope258;
			NameScope nameScope261 = _scope259;
			NameScope nameScope262 = _scope260;
			NameScope nameScope263 = _scope261;
			NameScope nameScope264 = _scope262;
			NameScope nameScope265 = _scope263;
			NameScope nameScope266 = _scope264;
			NameScope nameScope267 = _scope265;
			NameScope nameScope268 = _scope266;
			NameScope nameScope269 = _scope267;
			NameScope nameScope270 = _scope268;
			NameScope nameScope271 = _scope269;
			NameScope nameScope272 = _scope270;
			NameScope nameScope273 = _scope271;
			NameScope nameScope274 = _scope272;
			NameScope nameScope275 = _scope273;
			NameScope nameScope276 = _scope274;
			NameScope nameScope277 = _scope275;
			NameScope nameScope278 = _scope276;
			NameScope nameScope279 = _scope277;
			NameScope nameScope280 = _scope278;
			NameScope nameScope281 = _scope279;
			NameScope nameScope282 = _scope280;
			NameScope nameScope283 = _scope281;
			NameScope nameScope284 = _scope282;
			NameScope nameScope285 = _scope283;
			NameScope nameScope286 = _scope284;
			NameScope nameScope287 = _scope285;
			NameScope nameScope288 = _scope286;
			NameScope nameScope289 = _scope287;
			NameScope nameScope290 = _scope288;
			NameScope nameScope291 = _scope289;
			NameScope nameScope292 = _scope290;
			NameScope nameScope293 = _scope291;
			NameScope nameScope294 = _scope292;
			NameScope nameScope295 = _scope293;
			NameScope nameScope296 = _scope294;
			NameScope nameScope297 = _scope295;
			NameScope nameScope298 = _scope296;
			NameScope nameScope299 = _scope297;
			NameScope nameScope300 = _scope298;
			NameScope nameScope301 = _scope299;
			NameScope nameScope302 = _scope300;
			NameScope nameScope303 = _scope301;
			NameScope nameScope304 = _scope302;
			NameScope nameScope305 = _scope303;
			NameScope nameScope306 = _scope304;
			NameScope nameScope307 = _scope305;
			NameScope nameScope308 = _scope306;
			NameScope nameScope309 = _scope307;
			NameScope nameScope310 = _scope308;
			NameScope nameScope311 = _scope309;
			NameScope nameScope312 = _scope310;
			NameScope nameScope313 = _scope311;
			NameScope nameScope314 = _scope312;
			NameScope nameScope315 = _scope313;
			NameScope nameScope316 = _scope314;
			NameScope nameScope317 = _scope315;
			NameScope nameScope318 = _scope316;
			NameScope nameScope319 = _scope317;
			NameScope nameScope320 = _scope318;
			NameScope nameScope321 = _scope319;
			NameScope nameScope322 = _scope320;
			NameScope nameScope323 = _scope321;
			NameScope nameScope324 = _scope322;
			NameScope nameScope325 = _scope323;
			NameScope nameScope326 = _scope324;
			NameScope nameScope327 = _scope325;
			NameScope nameScope328 = _scope326;
			NameScope nameScope329 = _scope327;
			NameScope nameScope330 = _scope328;
			NameScope nameScope331 = _scope329;
			NameScope nameScope332 = _scope330;
			NameScope nameScope333 = _scope331;
			NameScope nameScope334 = _scope332;
			NameScope nameScope335 = _scope333;
			NameScope nameScope336 = _scope334;
			NameScope nameScope337 = _scope335;
			NameScope nameScope338 = _scope336;
			NameScope nameScope339 = _scope337;
			NameScope nameScope340 = _scope338;
			NameScope nameScope341 = _scope339;
			NameScope nameScope342 = _scope340;
			NameScope nameScope343 = _scope341;
			NameScope nameScope344 = _scope342;
			NameScope nameScope345 = _scope343;
			NameScope nameScope346 = _scope344;
			BindingExtension bindingExtension = new BindingExtension();
			Image image2 = new Image();
			BindingExtension bindingExtension2 = new BindingExtension();
			Label label15 = new Label();
			BindingExtension bindingExtension3 = new BindingExtension();
			BindingExtension bindingExtension4 = new BindingExtension();
			Label label16 = new Label();
			VerticalStackLayout verticalStackLayout12 = new VerticalStackLayout();
			StaticResourceExtension staticResourceExtension42 = new StaticResourceExtension();
			StaticResourceExtension staticResourceExtension43 = new StaticResourceExtension();
			BindingExtension bindingExtension5 = new BindingExtension();
			TapGestureRecognizer tapGestureRecognizer4 = new TapGestureRecognizer();
			StaticResourceExtension staticResourceExtension44 = new StaticResourceExtension();
			Label label17 = new Label();
			Border border9 = new Border();
			Grid grid8 = new Grid();
			NameScope nameScope347 = new NameScope();
			NameScope.SetNameScope(grid8, nameScope347);
			image2.transientNamescope = nameScope347;
			verticalStackLayout12.transientNamescope = nameScope347;
			label15.transientNamescope = nameScope347;
			label16.transientNamescope = nameScope347;
			border9.transientNamescope = nameScope347;
			tapGestureRecognizer4.transientNamescope = nameScope347;
			label17.transientNamescope = nameScope347;
			grid8.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(0.0, 4.0));
			grid8.SetValue(VisualElement.MinimumHeightRequestProperty, 56.0);
			grid8.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
			grid8.SetValue(Grid.ColumnSpacingProperty, 12.0);
			bindingExtension.Path = "Thumb";
			BindingBase binding = ((IMarkupExtension<BindingBase>)bindingExtension).ProvideValue((IServiceProvider)null);
			image2.SetBinding(Image.SourceProperty, binding);
			image2.SetValue(VisualElement.WidthRequestProperty, 48.0);
			image2.SetValue(VisualElement.HeightRequestProperty, 48.0);
			image2.SetValue(Image.AspectProperty, Aspect.AspectFill);
			Border thumbFrame2 = new Border();
			thumbFrame2.SetValue(Grid.ColumnProperty, 0);
			thumbFrame2.SetValue(VisualElement.WidthRequestProperty, 48.0);
			thumbFrame2.SetValue(VisualElement.HeightRequestProperty, 48.0);
			DesignV2.BindBg(thumbFrame2, "Surface2");
			thumbFrame2.SetValue(Border.StrokeThicknessProperty, 0.0);
			thumbFrame2.SetValue(Border.StrokeShapeProperty, new RoundRectangle
			{
				CornerRadius = new CornerRadius(DesignV2.RadiusSmall)
			});
			thumbFrame2.SetValue(Border.ContentProperty, image2);
			thumbFrame2.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			grid8.Children.Add(thumbFrame2);
			verticalStackLayout12.SetValue(Grid.ColumnProperty, 1);
			verticalStackLayout12.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			verticalStackLayout12.SetValue(StackBase.SpacingProperty, 2.0);
			bindingExtension2.Path = "Name";
			BindingBase binding2 = ((IMarkupExtension<BindingBase>)bindingExtension2).ProvideValue((IServiceProvider)null);
			label15.SetBinding(Label.TextProperty, binding2);
			label15.SetValue(Label.FontSizeProperty, 14.0);
			label15.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
			label15.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
			label15.SetValue(Label.MaxLinesProperty, 1);
			verticalStackLayout12.Children.Add(label15);
			bindingExtension3.Path = "Status";
			BindingBase binding3 = ((IMarkupExtension<BindingBase>)bindingExtension3).ProvideValue((IServiceProvider)null);
			label16.SetBinding(Label.TextProperty, binding3);
			label16.SetValue(Label.FontSizeProperty, 12.0);
			bindingExtension4.Path = "StatusColor";
			BindingBase binding4 = ((IMarkupExtension<BindingBase>)bindingExtension4).ProvideValue((IServiceProvider)null);
			label16.SetBinding(Label.TextColorProperty, binding4);
			label16.SetValue(Label.LineBreakModeProperty, LineBreakMode.TailTruncation);
			label16.SetValue(Label.MaxLinesProperty, 1);
			verticalStackLayout12.Children.Add(label16);
			grid8.Children.Add(verticalStackLayout12);
			border9.SetValue(Grid.ColumnProperty, 2);
			border9.SetValue(VisualElement.WidthRequestProperty, 48.0);
			border9.SetValue(VisualElement.HeightRequestProperty, 48.0);
			staticResourceExtension42.Key = "CardBorder";
			XamlServiceProvider xamlServiceProvider7 = new XamlServiceProvider();
			Type? typeFromHandle13 = typeof(IProvideValueTarget);
			int length;
			object[] array8 = new object[(length = parentValues.Length) + 2];
			Array.Copy(parentValues, 0, array8, 2, length);
			array8[0] = border9;
			array8[1] = grid8;
			object service7;
			xamlServiceProvider7.Add(typeFromHandle13, service7 = new SimpleValueTargetProvider(array8, Border.StrokeProperty, new NameScope[9] { nameScope347, nameScope347, nameScope347, nameScope63, nameScope59, nameScope47, nameScope37, nameScope7, nameScope2 }, notused: false));
			xamlServiceProvider7.Add(typeof(IReferenceProvider), service7);
			Type? typeFromHandle14 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver7 = new XmlNamespaceResolver();
			xmlNamespaceResolver7.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver7.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver7.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider7.Add(typeFromHandle14, new XamlTypeResolver(xmlNamespaceResolver7, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_0).Assembly));
			xamlServiceProvider7.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(51, 41)));
			object obj7 = ((IMarkupExtension)staticResourceExtension42).ProvideValue((IServiceProvider)xamlServiceProvider7);
			border9.SetValue(Border.StrokeProperty, (obj7 == null || !typeof(BindingBase).IsAssignableFrom(obj7.GetType())) ? obj7 : obj7);
			border9.SetValue(Border.StrokeThicknessProperty, 0.0);
			border9.SetValue(Border.StrokeShapeProperty, new Ellipse());
			staticResourceExtension43.Key = "CardBg";
			XamlServiceProvider xamlServiceProvider8 = new XamlServiceProvider();
			Type? typeFromHandle15 = typeof(IProvideValueTarget);
			int length2;
			object[] array9 = new object[(length2 = parentValues.Length) + 2];
			Array.Copy(parentValues, 0, array9, 2, length2);
			array9[0] = border9;
			array9[1] = grid8;
			object service8;
			xamlServiceProvider8.Add(typeFromHandle15, service8 = new SimpleValueTargetProvider(array9, VisualElement.BackgroundColorProperty, new NameScope[9] { nameScope347, nameScope347, nameScope347, nameScope63, nameScope59, nameScope47, nameScope37, nameScope7, nameScope2 }, notused: false));
			xamlServiceProvider8.Add(typeof(IReferenceProvider), service8);
			Type? typeFromHandle16 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver8 = new XmlNamespaceResolver();
			xmlNamespaceResolver8.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver8.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver8.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider8.Add(typeFromHandle16, new XamlTypeResolver(xmlNamespaceResolver8, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_0).Assembly));
			xamlServiceProvider8.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(52, 73)));
			object obj8 = ((IMarkupExtension)staticResourceExtension43).ProvideValue((IServiceProvider)xamlServiceProvider8);
			border9.SetValue(VisualElement.BackgroundColorProperty, (obj8 == null || !typeof(BindingBase).IsAssignableFrom(obj8.GetType())) ? obj8 : obj8);
			border9.BackgroundColor = Colors.Transparent;
			border9.Background = Microsoft.Maui.Controls.Brush.Transparent;
			border9.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border9.SetValue(View.HorizontalOptionsProperty, LayoutOptions.End);
			border9.SetValue(SemanticProperties.DescriptionProperty, "移除这张照片");
			border9.SetValue(SemanticProperties.HintProperty, "从列表移除，并删除这张照片的临时文件");
			tapGestureRecognizer4.Tapped += root.RemoveImage_Tapped;
			bindingExtension5.Path = ".";
			BindingBase binding5 = ((IMarkupExtension<BindingBase>)bindingExtension5).ProvideValue((IServiceProvider)null);
			tapGestureRecognizer4.SetBinding(TapGestureRecognizer.CommandParameterProperty, binding5);
			border9.GestureRecognizers.Add(tapGestureRecognizer4);
			label17.SetValue(Label.TextProperty, "✕");
			staticResourceExtension44.Key = "Gray400";
			XamlServiceProvider xamlServiceProvider9 = new XamlServiceProvider();
			Type? typeFromHandle17 = typeof(IProvideValueTarget);
			int length3;
			object[] array10 = new object[(length3 = parentValues.Length) + 3];
			Array.Copy(parentValues, 0, array10, 3, length3);
			array10[0] = label17;
			array10[1] = border9;
			array10[2] = grid8;
			object service9;
			xamlServiceProvider9.Add(typeFromHandle17, service9 = new SimpleValueTargetProvider(array10, Label.TextColorProperty, new NameScope[10] { nameScope347, nameScope347, nameScope347, nameScope347, nameScope63, nameScope59, nameScope47, nameScope37, nameScope7, nameScope2 }, notused: false));
			xamlServiceProvider9.Add(typeof(IReferenceProvider), service9);
			Type? typeFromHandle18 = typeof(IXamlTypeResolver);
			XmlNamespaceResolver xmlNamespaceResolver9 = new XmlNamespaceResolver();
			xmlNamespaceResolver9.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
			xmlNamespaceResolver9.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
			xmlNamespaceResolver9.Add("controls", "clr-namespace:ALHProMobile.Controls");
			xamlServiceProvider9.Add(typeFromHandle18, new XamlTypeResolver(xmlNamespaceResolver9, typeof(_003CInitializeComponent_003E_anonXamlCDataTemplate_0).Assembly));
			xamlServiceProvider9.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(57, 53)));
			object obj9 = ((IMarkupExtension)staticResourceExtension44).ProvideValue((IServiceProvider)xamlServiceProvider9);
			label17.SetValue(Label.TextColorProperty, (obj9 == null || !typeof(BindingBase).IsAssignableFrom(obj9.GetType())) ? obj9 : obj9);
			label17.SetValue(Label.FontSizeProperty, 14.0);
			label17.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			label17.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border9.SetValue(Border.ContentProperty, label17);
			border9.SetValue(Border.PaddingProperty, new Thickness(0.0));
			Image delIcon2 = new Image();
			delIcon2.StyleId = "ALHDeleteIcon";
			delIcon2.SetValue(Image.SourceProperty, ImageSource.FromFile("icon_delete.png"));
			delIcon2.SetValue(VisualElement.WidthRequestProperty, 20.0);
			delIcon2.SetValue(VisualElement.HeightRequestProperty, 20.0);
			delIcon2.SetValue(Image.AspectProperty, Aspect.AspectFit);
			delIcon2.SetValue(View.InputTransparentProperty, true);
			delIcon2.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
			delIcon2.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
			border9.SetValue(Border.ContentProperty, delIcon2);
			grid8.Children.Add(border9);
			return grid8;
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
		array11[3] = grid7;
		array11[4] = upscalePage;
		object service10;
		xamlServiceProvider10.Add(typeFromHandle19, service10 = new SimpleValueTargetProvider(array11, ActivityIndicator.ColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider10.Add(typeof(IReferenceProvider), service10);
		Type? typeFromHandle20 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver10 = new XmlNamespaceResolver();
		xmlNamespaceResolver10.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver10.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver10.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider10.Add(typeFromHandle20, new XamlTypeResolver(xmlNamespaceResolver10, typeof(UpscalePage).Assembly));
		xamlServiceProvider10.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(66, 36)));
		object obj10 = ((IMarkupExtension)staticResourceExtension7).ProvideValue((IServiceProvider)xamlServiceProvider10);
		activityIndicator.SetValue(ActivityIndicator.ColorProperty, (obj10 == null || !typeof(BindingBase).IsAssignableFrom(obj10.GetType())) ? obj10 : obj10);
		activityIndicator.SetValue(VisualElement.HeightRequestProperty, 52.0);
		activityIndicator.SetValue(VisualElement.WidthRequestProperty, 52.0);
		grid.Children.Add(activityIndicator);
		border.SetValue(Border.ContentProperty, grid);
		grid7.Children.Add(border);
		scrollView2.SetValue(Grid.RowProperty, 2);
		scrollView2.SetValue(ScrollView.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Never);
		verticalStackLayout6.SetValue(StackBase.SpacingProperty, 8.0);
		staticResourceExtension8.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider11 = new XamlServiceProvider();
		Type? typeFromHandle21 = typeof(IProvideValueTarget);
		object[] array12 = new object[0 + 5];
		array12[0] = border2;
		array12[1] = verticalStackLayout6;
		array12[2] = scrollView2;
		array12[3] = grid7;
		array12[4] = upscalePage;
		object service11;
		xamlServiceProvider11.Add(typeFromHandle21, service11 = new SimpleValueTargetProvider(array12, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider11.Add(typeof(IReferenceProvider), service11);
		Type? typeFromHandle22 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver11 = new XmlNamespaceResolver();
		xmlNamespaceResolver11.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver11.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver11.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider11.Add(typeFromHandle22, new XamlTypeResolver(xmlNamespaceResolver11, typeof(UpscalePage).Assembly));
		xamlServiceProvider11.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(73, 25)));
		object obj11 = ((IMarkupExtension)staticResourceExtension8).ProvideValue((IServiceProvider)xamlServiceProvider11);
		border2.SetValue(Border.StrokeProperty, (obj11 == null || !typeof(BindingBase).IsAssignableFrom(obj11.GetType())) ? obj11 : obj11);
		staticResourceExtension9.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider12 = new XamlServiceProvider();
		Type? typeFromHandle23 = typeof(IProvideValueTarget);
		object[] array13 = new object[0 + 5];
		array13[0] = border2;
		array13[1] = verticalStackLayout6;
		array13[2] = scrollView2;
		array13[3] = grid7;
		array13[4] = upscalePage;
		object service12;
		xamlServiceProvider12.Add(typeFromHandle23, service12 = new SimpleValueTargetProvider(array13, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider12.Add(typeof(IReferenceProvider), service12);
		Type? typeFromHandle24 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver12 = new XmlNamespaceResolver();
		xmlNamespaceResolver12.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver12.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver12.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider12.Add(typeFromHandle24, new XamlTypeResolver(xmlNamespaceResolver12, typeof(UpscalePage).Assembly));
		xamlServiceProvider12.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(73, 62)));
		object obj12 = ((IMarkupExtension)staticResourceExtension9).ProvideValue((IServiceProvider)xamlServiceProvider12);
		border2.SetValue(VisualElement.BackgroundColorProperty, (obj12 == null || !typeof(BindingBase).IsAssignableFrom(obj12.GetType())) ? obj12 : obj12);
		border2.SetValue(Border.StrokeThicknessProperty, 1.0);
		border2.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border2.SetValue(Border.PaddingProperty, new Thickness(16.0));
		verticalStackLayout3.SetValue(StackBase.SpacingProperty, 6.0);
		label3.SetValue(Label.TextProperty, "超分模型");
		label3.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension10.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider13 = new XamlServiceProvider();
		Type? typeFromHandle25 = typeof(IProvideValueTarget);
		object[] array14 = new object[0 + 7];
		array14[0] = label3;
		array14[1] = verticalStackLayout3;
		array14[2] = border2;
		array14[3] = verticalStackLayout6;
		array14[4] = scrollView2;
		array14[5] = grid7;
		array14[6] = upscalePage;
		object service13;
		xamlServiceProvider13.Add(typeFromHandle25, service13 = new SimpleValueTargetProvider(array14, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider13.Add(typeof(IReferenceProvider), service13);
		Type? typeFromHandle26 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver13 = new XmlNamespaceResolver();
		xmlNamespaceResolver13.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver13.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver13.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider13.Add(typeFromHandle26, new XamlTypeResolver(xmlNamespaceResolver13, typeof(UpscalePage).Assembly));
		xamlServiceProvider13.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(76, 58)));
		object obj13 = ((IMarkupExtension)staticResourceExtension10).ProvideValue((IServiceProvider)xamlServiceProvider13);
		label3.SetValue(Label.TextColorProperty, (obj13 == null || !typeof(BindingBase).IsAssignableFrom(obj13.GetType())) ? obj13 : obj13);
		verticalStackLayout3.Children.Add(label3);
		verticalStackLayout3.Children.Add(pillGroup);
		label4.SetValue(Label.TextProperty, "输出倍率");
		label4.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension11.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider14 = new XamlServiceProvider();
		Type? typeFromHandle27 = typeof(IProvideValueTarget);
		object[] array15 = new object[0 + 7];
		array15[0] = label4;
		array15[1] = verticalStackLayout3;
		array15[2] = border2;
		array15[3] = verticalStackLayout6;
		array15[4] = scrollView2;
		array15[5] = grid7;
		array15[6] = upscalePage;
		object service14;
		xamlServiceProvider14.Add(typeFromHandle27, service14 = new SimpleValueTargetProvider(array15, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider14.Add(typeof(IReferenceProvider), service14);
		Type? typeFromHandle28 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver14 = new XmlNamespaceResolver();
		xmlNamespaceResolver14.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver14.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver14.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider14.Add(typeFromHandle28, new XamlTypeResolver(xmlNamespaceResolver14, typeof(UpscalePage).Assembly));
		xamlServiceProvider14.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(79, 58)));
		object obj14 = ((IMarkupExtension)staticResourceExtension11).ProvideValue((IServiceProvider)xamlServiceProvider14);
		label4.SetValue(Label.TextColorProperty, (obj14 == null || !typeof(BindingBase).IsAssignableFrom(obj14.GetType())) ? obj14 : obj14);
		verticalStackLayout3.Children.Add(label4);
		verticalStackLayout3.Children.Add(pillGroup2);
		border2.SetValue(Border.ContentProperty, verticalStackLayout3);
		verticalStackLayout6.Children.Add(border2);
		staticResourceExtension12.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider15 = new XamlServiceProvider();
		Type? typeFromHandle29 = typeof(IProvideValueTarget);
		object[] array16 = new object[0 + 5];
		array16[0] = border3;
		array16[1] = verticalStackLayout6;
		array16[2] = scrollView2;
		array16[3] = grid7;
		array16[4] = upscalePage;
		object service15;
		xamlServiceProvider15.Add(typeFromHandle29, service15 = new SimpleValueTargetProvider(array16, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider15.Add(typeof(IReferenceProvider), service15);
		Type? typeFromHandle30 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver15 = new XmlNamespaceResolver();
		xmlNamespaceResolver15.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver15.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver15.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider15.Add(typeFromHandle30, new XamlTypeResolver(xmlNamespaceResolver15, typeof(UpscalePage).Assembly));
		xamlServiceProvider15.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(84, 25)));
		object obj15 = ((IMarkupExtension)staticResourceExtension12).ProvideValue((IServiceProvider)xamlServiceProvider15);
		border3.SetValue(Border.StrokeProperty, (obj15 == null || !typeof(BindingBase).IsAssignableFrom(obj15.GetType())) ? obj15 : obj15);
		staticResourceExtension13.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider16 = new XamlServiceProvider();
		Type? typeFromHandle31 = typeof(IProvideValueTarget);
		object[] array17 = new object[0 + 5];
		array17[0] = border3;
		array17[1] = verticalStackLayout6;
		array17[2] = scrollView2;
		array17[3] = grid7;
		array17[4] = upscalePage;
		object service16;
		xamlServiceProvider16.Add(typeFromHandle31, service16 = new SimpleValueTargetProvider(array17, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider16.Add(typeof(IReferenceProvider), service16);
		Type? typeFromHandle32 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver16 = new XmlNamespaceResolver();
		xmlNamespaceResolver16.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver16.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver16.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider16.Add(typeFromHandle32, new XamlTypeResolver(xmlNamespaceResolver16, typeof(UpscalePage).Assembly));
		xamlServiceProvider16.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(84, 62)));
		object obj16 = ((IMarkupExtension)staticResourceExtension13).ProvideValue((IServiceProvider)xamlServiceProvider16);
		border3.SetValue(VisualElement.BackgroundColorProperty, (obj16 == null || !typeof(BindingBase).IsAssignableFrom(obj16.GetType())) ? obj16 : obj16);
		border3.SetValue(Border.StrokeThicknessProperty, 1.0);
		border3.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border3.SetValue(Border.PaddingProperty, new Thickness(16.0));
		verticalStackLayout4.SetValue(StackBase.SpacingProperty, 4.0);
		label5.SetValue(Label.TextProperty, "降噪");
		label5.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension14.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider17 = new XamlServiceProvider();
		Type? typeFromHandle33 = typeof(IProvideValueTarget);
		object[] array18 = new object[0 + 7];
		array18[0] = label5;
		array18[1] = verticalStackLayout4;
		array18[2] = border3;
		array18[3] = verticalStackLayout6;
		array18[4] = scrollView2;
		array18[5] = grid7;
		array18[6] = upscalePage;
		object service17;
		xamlServiceProvider17.Add(typeFromHandle33, service17 = new SimpleValueTargetProvider(array18, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider17.Add(typeof(IReferenceProvider), service17);
		Type? typeFromHandle34 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver17 = new XmlNamespaceResolver();
		xmlNamespaceResolver17.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver17.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver17.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider17.Add(typeFromHandle34, new XamlTypeResolver(xmlNamespaceResolver17, typeof(UpscalePage).Assembly));
		xamlServiceProvider17.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(87, 56)));
		object obj17 = ((IMarkupExtension)staticResourceExtension14).ProvideValue((IServiceProvider)xamlServiceProvider17);
		label5.SetValue(Label.TextColorProperty, (obj17 == null || !typeof(BindingBase).IsAssignableFrom(obj17.GetType())) ? obj17 : obj17);
		verticalStackLayout4.Children.Add(label5);
		verticalStackLayout4.Children.Add(pillGroup3);
		border3.SetValue(Border.ContentProperty, verticalStackLayout4);
		verticalStackLayout6.Children.Add(border3);
		staticResourceExtension15.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider18 = new XamlServiceProvider();
		Type? typeFromHandle35 = typeof(IProvideValueTarget);
		object[] array19 = new object[0 + 5];
		array19[0] = border4;
		array19[1] = verticalStackLayout6;
		array19[2] = scrollView2;
		array19[3] = grid7;
		array19[4] = upscalePage;
		object service18;
		xamlServiceProvider18.Add(typeFromHandle35, service18 = new SimpleValueTargetProvider(array19, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider18.Add(typeof(IReferenceProvider), service18);
		Type? typeFromHandle36 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver18 = new XmlNamespaceResolver();
		xmlNamespaceResolver18.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver18.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver18.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider18.Add(typeFromHandle36, new XamlTypeResolver(xmlNamespaceResolver18, typeof(UpscalePage).Assembly));
		xamlServiceProvider18.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(92, 25)));
		object obj18 = ((IMarkupExtension)staticResourceExtension15).ProvideValue((IServiceProvider)xamlServiceProvider18);
		border4.SetValue(Border.StrokeProperty, (obj18 == null || !typeof(BindingBase).IsAssignableFrom(obj18.GetType())) ? obj18 : obj18);
		staticResourceExtension16.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider19 = new XamlServiceProvider();
		Type? typeFromHandle37 = typeof(IProvideValueTarget);
		object[] array20 = new object[0 + 5];
		array20[0] = border4;
		array20[1] = verticalStackLayout6;
		array20[2] = scrollView2;
		array20[3] = grid7;
		array20[4] = upscalePage;
		object service19;
		xamlServiceProvider19.Add(typeFromHandle37, service19 = new SimpleValueTargetProvider(array20, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider19.Add(typeof(IReferenceProvider), service19);
		Type? typeFromHandle38 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver19 = new XmlNamespaceResolver();
		xmlNamespaceResolver19.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver19.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver19.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider19.Add(typeFromHandle38, new XamlTypeResolver(xmlNamespaceResolver19, typeof(UpscalePage).Assembly));
		xamlServiceProvider19.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(92, 62)));
		object obj19 = ((IMarkupExtension)staticResourceExtension16).ProvideValue((IServiceProvider)xamlServiceProvider19);
		border4.SetValue(VisualElement.BackgroundColorProperty, (obj19 == null || !typeof(BindingBase).IsAssignableFrom(obj19.GetType())) ? obj19 : obj19);
		border4.SetValue(Border.StrokeThicknessProperty, 1.0);
		border4.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border4.SetValue(Border.PaddingProperty, new Thickness(16.0));
		verticalStackLayout5.SetValue(StackBase.SpacingProperty, 6.0);
		label6.SetValue(Label.TextProperty, "增强(可调整)");
		label6.SetValue(Label.FontSizeProperty, 13.0);
		staticResourceExtension17.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider20 = new XamlServiceProvider();
		Type? typeFromHandle39 = typeof(IProvideValueTarget);
		object[] array21 = new object[0 + 7];
		array21[0] = label6;
		array21[1] = verticalStackLayout5;
		array21[2] = border4;
		array21[3] = verticalStackLayout6;
		array21[4] = scrollView2;
		array21[5] = grid7;
		array21[6] = upscalePage;
		object service20;
		xamlServiceProvider20.Add(typeFromHandle39, service20 = new SimpleValueTargetProvider(array21, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider20.Add(typeof(IReferenceProvider), service20);
		Type? typeFromHandle40 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver20 = new XmlNamespaceResolver();
		xmlNamespaceResolver20.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver20.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver20.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider20.Add(typeFromHandle40, new XamlTypeResolver(xmlNamespaceResolver20, typeof(UpscalePage).Assembly));
		xamlServiceProvider20.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(95, 61)));
		object obj20 = ((IMarkupExtension)staticResourceExtension17).ProvideValue((IServiceProvider)xamlServiceProvider20);
		label6.SetValue(Label.TextColorProperty, (obj20 == null || !typeof(BindingBase).IsAssignableFrom(obj20.GetType())) ? obj20 : obj20);
		verticalStackLayout5.Children.Add(label6);
		slideRow.Title = "清晰度";
		verticalStackLayout5.Children.Add(slideRow);
		slideRow2.Title = "锐化";
		verticalStackLayout5.Children.Add(slideRow2);
		slideRow3.Title = "钝化蒙版";
		verticalStackLayout5.Children.Add(slideRow3);
		slideRow4.Title = "去雾";
		verticalStackLayout5.Children.Add(slideRow4);
		slideRow5.Title = "细节";
		verticalStackLayout5.Children.Add(slideRow5);
		slideRow6.Title = "去模糊";
		verticalStackLayout5.Children.Add(slideRow6);
		border4.SetValue(Border.ContentProperty, verticalStackLayout5);
		verticalStackLayout6.Children.Add(border4);
		staticResourceExtension18.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider21 = new XamlServiceProvider();
		Type? typeFromHandle41 = typeof(IProvideValueTarget);
		object[] array22 = new object[0 + 5];
		array22[0] = border5;
		array22[1] = verticalStackLayout6;
		array22[2] = scrollView2;
		array22[3] = grid7;
		array22[4] = upscalePage;
		object service21;
		xamlServiceProvider21.Add(typeFromHandle41, service21 = new SimpleValueTargetProvider(array22, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider21.Add(typeof(IReferenceProvider), service21);
		Type? typeFromHandle42 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver21 = new XmlNamespaceResolver();
		xmlNamespaceResolver21.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver21.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver21.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider21.Add(typeFromHandle42, new XamlTypeResolver(xmlNamespaceResolver21, typeof(UpscalePage).Assembly));
		xamlServiceProvider21.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(106, 25)));
		object obj21 = ((IMarkupExtension)staticResourceExtension18).ProvideValue((IServiceProvider)xamlServiceProvider21);
		border5.SetValue(Border.StrokeProperty, (obj21 == null || !typeof(BindingBase).IsAssignableFrom(obj21.GetType())) ? obj21 : obj21);
		staticResourceExtension19.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider22 = new XamlServiceProvider();
		Type? typeFromHandle43 = typeof(IProvideValueTarget);
		object[] array23 = new object[0 + 5];
		array23[0] = border5;
		array23[1] = verticalStackLayout6;
		array23[2] = scrollView2;
		array23[3] = grid7;
		array23[4] = upscalePage;
		object service22;
		xamlServiceProvider22.Add(typeFromHandle43, service22 = new SimpleValueTargetProvider(array23, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider22.Add(typeof(IReferenceProvider), service22);
		Type? typeFromHandle44 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver22 = new XmlNamespaceResolver();
		xmlNamespaceResolver22.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver22.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver22.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider22.Add(typeFromHandle44, new XamlTypeResolver(xmlNamespaceResolver22, typeof(UpscalePage).Assembly));
		xamlServiceProvider22.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(106, 62)));
		object obj22 = ((IMarkupExtension)staticResourceExtension19).ProvideValue((IServiceProvider)xamlServiceProvider22);
		border5.SetValue(VisualElement.BackgroundColorProperty, (obj22 == null || !typeof(BindingBase).IsAssignableFrom(obj22.GetType())) ? obj22 : obj22);
		border5.SetValue(Border.StrokeThicknessProperty, 1.0);
		border5.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border5.SetValue(Border.PaddingProperty, new Thickness(16.0));
		grid2.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)));
		grid2.SetValue(Grid.ColumnSpacingProperty, 10.0);
		label7.SetValue(Label.TextProperty, "导出格式");
		staticResourceExtension20.Key = "Gray400";
		XamlServiceProvider xamlServiceProvider23 = new XamlServiceProvider();
		Type? typeFromHandle45 = typeof(IProvideValueTarget);
		object[] array24 = new object[0 + 7];
		array24[0] = label7;
		array24[1] = grid2;
		array24[2] = border5;
		array24[3] = verticalStackLayout6;
		array24[4] = scrollView2;
		array24[5] = grid7;
		array24[6] = upscalePage;
		object service23;
		xamlServiceProvider23.Add(typeFromHandle45, service23 = new SimpleValueTargetProvider(array24, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider23.Add(typeof(IReferenceProvider), service23);
		Type? typeFromHandle46 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver23 = new XmlNamespaceResolver();
		xmlNamespaceResolver23.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver23.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver23.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider23.Add(typeFromHandle46, new XamlTypeResolver(xmlNamespaceResolver23, typeof(UpscalePage).Assembly));
		xamlServiceProvider23.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(109, 44)));
		object obj23 = ((IMarkupExtension)staticResourceExtension20).ProvideValue((IServiceProvider)xamlServiceProvider23);
		label7.SetValue(Label.TextColorProperty, (obj23 == null || !typeof(BindingBase).IsAssignableFrom(obj23.GetType())) ? obj23 : obj23);
		label7.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		grid2.Children.Add(label7);
		pillGroup4.SetValue(Grid.ColumnProperty, 1);
		grid2.Children.Add(pillGroup4);
		border5.SetValue(Border.ContentProperty, grid2);
		verticalStackLayout6.Children.Add(border5);
		border6.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		staticResourceExtension21.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider24 = new XamlServiceProvider();
		Type? typeFromHandle47 = typeof(IProvideValueTarget);
		object[] array25 = new object[0 + 5];
		array25[0] = border6;
		array25[1] = verticalStackLayout6;
		array25[2] = scrollView2;
		array25[3] = grid7;
		array25[4] = upscalePage;
		object service24;
		xamlServiceProvider24.Add(typeFromHandle47, service24 = new SimpleValueTargetProvider(array25, Border.StrokeProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider24.Add(typeof(IReferenceProvider), service24);
		Type? typeFromHandle48 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver24 = new XmlNamespaceResolver();
		xmlNamespaceResolver24.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver24.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver24.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider24.Add(typeFromHandle48, new XamlTypeResolver(xmlNamespaceResolver24, typeof(UpscalePage).Assembly));
		xamlServiceProvider24.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(118, 25)));
		object obj24 = ((IMarkupExtension)staticResourceExtension21).ProvideValue((IServiceProvider)xamlServiceProvider24);
		border6.SetValue(Border.StrokeProperty, (obj24 == null || !typeof(BindingBase).IsAssignableFrom(obj24.GetType())) ? obj24 : obj24);
		staticResourceExtension22.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider25 = new XamlServiceProvider();
		Type? typeFromHandle49 = typeof(IProvideValueTarget);
		object[] array26 = new object[0 + 5];
		array26[0] = border6;
		array26[1] = verticalStackLayout6;
		array26[2] = scrollView2;
		array26[3] = grid7;
		array26[4] = upscalePage;
		object service25;
		xamlServiceProvider25.Add(typeFromHandle49, service25 = new SimpleValueTargetProvider(array26, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider25.Add(typeof(IReferenceProvider), service25);
		Type? typeFromHandle50 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver25 = new XmlNamespaceResolver();
		xmlNamespaceResolver25.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver25.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver25.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider25.Add(typeFromHandle50, new XamlTypeResolver(xmlNamespaceResolver25, typeof(UpscalePage).Assembly));
		xamlServiceProvider25.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(118, 62)));
		object obj25 = ((IMarkupExtension)staticResourceExtension22).ProvideValue((IServiceProvider)xamlServiceProvider25);
		border6.SetValue(VisualElement.BackgroundColorProperty, (obj25 == null || !typeof(BindingBase).IsAssignableFrom(obj25.GetType())) ? obj25 : obj25);
		border6.SetValue(Border.StrokeThicknessProperty, 1.0);
		border6.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border6.SetValue(Border.PaddingProperty, new Thickness(16.0));
		scrollView.SetValue(VisualElement.HeightRequestProperty, 104.0);
		scrollView.SetValue(ScrollView.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Never);
		label8.SetValue(Label.TextProperty, "");
		label8.SetValue(Label.FontSizeProperty, 10.0);
		staticResourceExtension23.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider26 = new XamlServiceProvider();
		Type? typeFromHandle51 = typeof(IProvideValueTarget);
		object[] array27 = new object[0 + 7];
		array27[0] = label8;
		array27[1] = scrollView;
		array27[2] = border6;
		array27[3] = verticalStackLayout6;
		array27[4] = scrollView2;
		array27[5] = grid7;
		array27[6] = upscalePage;
		object service26;
		xamlServiceProvider26.Add(typeFromHandle51, service26 = new SimpleValueTargetProvider(array27, Label.TextColorProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider26.Add(typeof(IReferenceProvider), service26);
		Type? typeFromHandle52 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver26 = new XmlNamespaceResolver();
		xmlNamespaceResolver26.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver26.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver26.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider26.Add(typeFromHandle52, new XamlTypeResolver(xmlNamespaceResolver26, typeof(UpscalePage).Assembly));
		xamlServiceProvider26.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(122, 72)));
		object obj26 = ((IMarkupExtension)staticResourceExtension23).ProvideValue((IServiceProvider)xamlServiceProvider26);
		label8.SetValue(Label.TextColorProperty, (obj26 == null || !typeof(BindingBase).IsAssignableFrom(obj26.GetType())) ? obj26 : obj26);
		label8.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		label8.SetValue(Label.FontFamilyProperty, "monospace");
		scrollView.Content = label8;
		border6.SetValue(Border.ContentProperty, scrollView);
		verticalStackLayout6.Children.Add(border6);
		boxView.SetValue(VisualElement.HeightRequestProperty, 28.0);
		boxView.SetValue(BoxView.ColorProperty, Colors.Transparent);
		verticalStackLayout6.Children.Add(boxView);
		scrollView2.Content = verticalStackLayout6;
		grid7.Children.Add(scrollView2);
		verticalStackLayout7.SetValue(Grid.RowProperty, 3);
		verticalStackLayout7.SetValue(StackBase.SpacingProperty, 6.0);
		button2.SetValue(Button.TextProperty, "开始处理");
		button2.SetValue(VisualElement.IsEnabledProperty, false);
		staticResourceExtension24.Key = "CardBtn";
		XamlServiceProvider xamlServiceProvider27 = new XamlServiceProvider();
		Type? typeFromHandle53 = typeof(IProvideValueTarget);
		object[] array28 = new object[0 + 4];
		array28[0] = button2;
		array28[1] = verticalStackLayout7;
		array28[2] = grid7;
		array28[3] = upscalePage;
		object service27;
		xamlServiceProvider27.Add(typeFromHandle53, service27 = new SimpleValueTargetProvider(array28, VisualElement.StyleProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider27.Add(typeof(IReferenceProvider), service27);
		Type? typeFromHandle54 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver27 = new XmlNamespaceResolver();
		xmlNamespaceResolver27.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver27.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver27.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider27.Add(typeFromHandle54, new XamlTypeResolver(xmlNamespaceResolver27, typeof(UpscalePage).Assembly));
		xamlServiceProvider27.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(134, 21)));
		object obj27 = ((IMarkupExtension)staticResourceExtension24).ProvideValue((IServiceProvider)xamlServiceProvider27);
		button2.SetValue(VisualElement.StyleProperty, (obj27 == null || !typeof(BindingBase).IsAssignableFrom(obj27.GetType())) ? obj27 : obj27);
		button2.Clicked += upscalePage.RunBtn_Clicked;
		verticalStackLayout7.Children.Add(button2);
		label9.SetValue(Label.TextProperty, "处理中:上方参数已锁定,本次不响应调整;停止后可修改");
		label9.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		label9.SetValue(Label.FontSizeProperty, 10.0);
		staticResourceExtension25.Key = "Gray500";
		XamlServiceProvider xamlServiceProvider28 = new XamlServiceProvider();
		Type? typeFromHandle55 = typeof(IProvideValueTarget);
		object[] array29 = new object[0 + 4];
		array29[0] = label9;
		array29[1] = verticalStackLayout7;
		array29[2] = grid7;
		array29[3] = upscalePage;
		object service28;
		xamlServiceProvider28.Add(typeFromHandle55, service28 = new SimpleValueTargetProvider(array29, Label.TextColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider28.Add(typeof(IReferenceProvider), service28);
		Type? typeFromHandle56 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver28 = new XmlNamespaceResolver();
		xmlNamespaceResolver28.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver28.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver28.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider28.Add(typeFromHandle56, new XamlTypeResolver(xmlNamespaceResolver28, typeof(UpscalePage).Assembly));
		xamlServiceProvider28.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(136, 34)));
		object obj28 = ((IMarkupExtension)staticResourceExtension25).ProvideValue((IServiceProvider)xamlServiceProvider28);
		label9.SetValue(Label.TextColorProperty, (obj28 == null || !typeof(BindingBase).IsAssignableFrom(obj28.GetType())) ? obj28 : obj28);
		label9.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		label9.SetValue(Label.HorizontalTextAlignmentProperty, TextAlignment.Center);
		verticalStackLayout7.Children.Add(label9);
		grid7.Children.Add(verticalStackLayout7);
		verticalStackLayout9.SetValue(Grid.RowProperty, 4);
		verticalStackLayout9.SetValue(StackBase.SpacingProperty, 6.0);
		verticalStackLayout8.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		verticalStackLayout8.SetValue(StackBase.SpacingProperty, 6.0);
		progressBar.SetValue(ProgressBar.ProgressProperty, 0.0);
		staticResourceExtension26.Key = "Primary";
		XamlServiceProvider xamlServiceProvider29 = new XamlServiceProvider();
		Type? typeFromHandle57 = typeof(IProvideValueTarget);
		object[] array30 = new object[0 + 5];
		array30[0] = progressBar;
		array30[1] = verticalStackLayout8;
		array30[2] = verticalStackLayout9;
		array30[3] = grid7;
		array30[4] = upscalePage;
		object service29;
		xamlServiceProvider29.Add(typeFromHandle57, service29 = new SimpleValueTargetProvider(array30, ProgressBar.ProgressColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider29.Add(typeof(IReferenceProvider), service29);
		Type? typeFromHandle58 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver29 = new XmlNamespaceResolver();
		xmlNamespaceResolver29.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver29.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver29.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider29.Add(typeFromHandle58, new XamlTypeResolver(xmlNamespaceResolver29, typeof(UpscalePage).Assembly));
		xamlServiceProvider29.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(144, 60)));
		object obj29 = ((IMarkupExtension)staticResourceExtension26).ProvideValue((IServiceProvider)xamlServiceProvider29);
		progressBar.SetValue(ProgressBar.ProgressColorProperty, (obj29 == null || !typeof(BindingBase).IsAssignableFrom(obj29.GetType())) ? obj29 : obj29);
		staticResourceExtension27.Key = "Gray900";
		XamlServiceProvider xamlServiceProvider30 = new XamlServiceProvider();
		Type? typeFromHandle59 = typeof(IProvideValueTarget);
		object[] array31 = new object[0 + 5];
		array31[0] = progressBar;
		array31[1] = verticalStackLayout8;
		array31[2] = verticalStackLayout9;
		array31[3] = grid7;
		array31[4] = upscalePage;
		object service30;
		xamlServiceProvider30.Add(typeFromHandle59, service30 = new SimpleValueTargetProvider(array31, VisualElement.BackgroundColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider30.Add(typeof(IReferenceProvider), service30);
		Type? typeFromHandle60 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver30 = new XmlNamespaceResolver();
		xmlNamespaceResolver30.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver30.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver30.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider30.Add(typeFromHandle60, new XamlTypeResolver(xmlNamespaceResolver30, typeof(UpscalePage).Assembly));
		xamlServiceProvider30.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(145, 30)));
		object obj30 = ((IMarkupExtension)staticResourceExtension27).ProvideValue((IServiceProvider)xamlServiceProvider30);
		progressBar.SetValue(VisualElement.BackgroundColorProperty, (obj30 == null || !typeof(BindingBase).IsAssignableFrom(obj30.GetType())) ? obj30 : obj30);
		progressBar.SetValue(VisualElement.HeightRequestProperty, 6.0);
		verticalStackLayout8.Children.Add(progressBar);
		label10.SetValue(Label.TextProperty, "");
		label10.SetValue(Label.FontSizeProperty, 12.0);
		staticResourceExtension28.Key = "Gray300";
		XamlServiceProvider xamlServiceProvider31 = new XamlServiceProvider();
		Type? typeFromHandle61 = typeof(IProvideValueTarget);
		object[] array32 = new object[0 + 5];
		array32[0] = label10;
		array32[1] = verticalStackLayout8;
		array32[2] = verticalStackLayout9;
		array32[3] = grid7;
		array32[4] = upscalePage;
		object service31;
		xamlServiceProvider31.Add(typeFromHandle61, service31 = new SimpleValueTargetProvider(array32, Label.TextColorProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider31.Add(typeof(IReferenceProvider), service31);
		Type? typeFromHandle62 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver31 = new XmlNamespaceResolver();
		xmlNamespaceResolver31.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver31.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver31.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider31.Add(typeFromHandle62, new XamlTypeResolver(xmlNamespaceResolver31, typeof(UpscalePage).Assembly));
		xamlServiceProvider31.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(146, 62)));
		object obj31 = ((IMarkupExtension)staticResourceExtension28).ProvideValue((IServiceProvider)xamlServiceProvider31);
		label10.SetValue(Label.TextColorProperty, (obj31 == null || !typeof(BindingBase).IsAssignableFrom(obj31.GetType())) ? obj31 : obj31);
		label10.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		verticalStackLayout8.Children.Add(label10);
		verticalStackLayout9.Children.Add(verticalStackLayout8);
		grid3.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		grid3.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)));
		grid3.SetValue(Grid.ColumnSpacingProperty, 10.0);
		button3.SetValue(Button.TextProperty, "暂停");
		staticResourceExtension29.Key = "GhostBtn";
		XamlServiceProvider xamlServiceProvider32 = new XamlServiceProvider();
		Type? typeFromHandle63 = typeof(IProvideValueTarget);
		object[] array33 = new object[0 + 5];
		array33[0] = button3;
		array33[1] = grid3;
		array33[2] = verticalStackLayout9;
		array33[3] = grid7;
		array33[4] = upscalePage;
		object service32;
		xamlServiceProvider32.Add(typeFromHandle63, service32 = new SimpleValueTargetProvider(array33, VisualElement.StyleProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider32.Add(typeof(IReferenceProvider), service32);
		Type? typeFromHandle64 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver32 = new XmlNamespaceResolver();
		xmlNamespaceResolver32.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver32.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver32.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider32.Add(typeFromHandle64, new XamlTypeResolver(xmlNamespaceResolver32, typeof(UpscalePage).Assembly));
		xamlServiceProvider32.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(151, 53)));
		object obj32 = ((IMarkupExtension)staticResourceExtension29).ProvideValue((IServiceProvider)xamlServiceProvider32);
		button3.SetValue(VisualElement.StyleProperty, (obj32 == null || !typeof(BindingBase).IsAssignableFrom(obj32.GetType())) ? obj32 : obj32);
		button3.SetValue(VisualElement.HeightRequestProperty, 44.0);
		button3.Clicked += upscalePage.PauseBtn_Clicked;
		grid3.Children.Add(button3);
		button4.SetValue(Button.TextProperty, "停止");
		button4.SetValue(Grid.ColumnProperty, 1);
		staticResourceExtension30.Key = "DangerBtn";
		XamlServiceProvider xamlServiceProvider33 = new XamlServiceProvider();
		Type? typeFromHandle65 = typeof(IProvideValueTarget);
		object[] array34 = new object[0 + 5];
		array34[0] = button4;
		array34[1] = grid3;
		array34[2] = verticalStackLayout9;
		array34[3] = grid7;
		array34[4] = upscalePage;
		object service33;
		xamlServiceProvider33.Add(typeFromHandle65, service33 = new SimpleValueTargetProvider(array34, VisualElement.StyleProperty, new NameScope[6] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider33.Add(typeof(IReferenceProvider), service33);
		Type? typeFromHandle66 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver33 = new XmlNamespaceResolver();
		xmlNamespaceResolver33.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver33.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver33.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider33.Add(typeFromHandle66, new XamlTypeResolver(xmlNamespaceResolver33, typeof(UpscalePage).Assembly));
		xamlServiceProvider33.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(154, 25)));
		object obj33 = ((IMarkupExtension)staticResourceExtension30).ProvideValue((IServiceProvider)xamlServiceProvider33);
		button4.SetValue(VisualElement.StyleProperty, (obj33 == null || !typeof(BindingBase).IsAssignableFrom(obj33.GetType())) ? obj33 : obj33);
		button4.SetValue(VisualElement.HeightRequestProperty, 44.0);
		button4.Clicked += upscalePage.CancelBtn_Clicked;
		grid3.Children.Add(button4);
		verticalStackLayout9.Children.Add(grid3);
		grid7.Children.Add(verticalStackLayout9);
		grid5.SetValue(Grid.RowProperty, 0);
		grid5.SetValue(Grid.RowSpanProperty, 5);
		grid5.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		staticResourceExtension31.Key = "OverlayMask";
		XamlServiceProvider xamlServiceProvider34 = new XamlServiceProvider();
		Type? typeFromHandle67 = typeof(IProvideValueTarget);
		object[] array35 = new object[0 + 3];
		array35[0] = grid5;
		array35[1] = grid7;
		array35[2] = upscalePage;
		object service34;
		xamlServiceProvider34.Add(typeFromHandle67, service34 = new SimpleValueTargetProvider(array35, VisualElement.BackgroundColorProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider34.Add(typeof(IReferenceProvider), service34);
		Type? typeFromHandle68 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver34 = new XmlNamespaceResolver();
		xmlNamespaceResolver34.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver34.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver34.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider34.Add(typeFromHandle68, new XamlTypeResolver(xmlNamespaceResolver34, typeof(UpscalePage).Assembly));
		xamlServiceProvider34.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(161, 15)));
		object obj34 = ((IMarkupExtension)staticResourceExtension31).ProvideValue((IServiceProvider)xamlServiceProvider34);
		grid5.SetValue(VisualElement.BackgroundColorProperty, (obj34 == null || !typeof(BindingBase).IsAssignableFrom(obj34.GetType())) ? obj34 : obj34);
		tapGestureRecognizer2.Tapped += upscalePage.StopOverlay_Tapped;
		grid5.GestureRecognizers.Add(tapGestureRecognizer2);
		staticResourceExtension32.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider35 = new XamlServiceProvider();
		Type? typeFromHandle69 = typeof(IProvideValueTarget);
		object[] array36 = new object[0 + 4];
		array36[0] = border7;
		array36[1] = grid5;
		array36[2] = grid7;
		array36[3] = upscalePage;
		object service35;
		xamlServiceProvider35.Add(typeFromHandle69, service35 = new SimpleValueTargetProvider(array36, VisualElement.BackgroundColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider35.Add(typeof(IReferenceProvider), service35);
		Type? typeFromHandle70 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver35 = new XmlNamespaceResolver();
		xmlNamespaceResolver35.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver35.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver35.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider35.Add(typeFromHandle70, new XamlTypeResolver(xmlNamespaceResolver35, typeof(UpscalePage).Assembly));
		xamlServiceProvider35.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(165, 21)));
		object obj35 = ((IMarkupExtension)staticResourceExtension32).ProvideValue((IServiceProvider)xamlServiceProvider35);
		border7.SetValue(VisualElement.BackgroundColorProperty, (obj35 == null || !typeof(BindingBase).IsAssignableFrom(obj35.GetType())) ? obj35 : obj35);
		staticResourceExtension33.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider36 = new XamlServiceProvider();
		Type? typeFromHandle71 = typeof(IProvideValueTarget);
		object[] array37 = new object[0 + 4];
		array37[0] = border7;
		array37[1] = grid5;
		array37[2] = grid7;
		array37[3] = upscalePage;
		object service36;
		xamlServiceProvider36.Add(typeFromHandle71, service36 = new SimpleValueTargetProvider(array37, Border.StrokeProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider36.Add(typeof(IReferenceProvider), service36);
		Type? typeFromHandle72 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver36 = new XmlNamespaceResolver();
		xmlNamespaceResolver36.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver36.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver36.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider36.Add(typeFromHandle72, new XamlTypeResolver(xmlNamespaceResolver36, typeof(UpscalePage).Assembly));
		xamlServiceProvider36.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(165, 63)));
		object obj36 = ((IMarkupExtension)staticResourceExtension33).ProvideValue((IServiceProvider)xamlServiceProvider36);
		border7.SetValue(Border.StrokeProperty, (obj36 == null || !typeof(BindingBase).IsAssignableFrom(obj36.GetType())) ? obj36 : obj36);
		border7.SetValue(Border.StrokeThicknessProperty, 1.0);
		border7.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border7.SetValue(Border.PaddingProperty, new Thickness(16.0));
		border7.SetValue(View.MarginProperty, new Thickness(16.0));
		border7.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		verticalStackLayout10.SetValue(StackBase.SpacingProperty, 12.0);
		label11.SetValue(Label.TextProperty, "真的要停止吗");
		DesignV2.BindText(label11, "TextPrimary");
		label11.SetValue(Label.FontSizeProperty, DesignV2.FontTitle);
		label11.SetValue(Label.FontAttributesProperty, FontAttributes.Bold);
		verticalStackLayout10.Children.Add(label11);
		label12.SetValue(Label.TextProperty, "将会停止处理,并清理这次产生的临时文件。已经做完的部分不会保留。");
		staticResourceExtension34.Key = "TextBody";
		XamlServiceProvider xamlServiceProvider37 = new XamlServiceProvider();
		Type? typeFromHandle73 = typeof(IProvideValueTarget);
		object[] array38 = new object[0 + 6];
		array38[0] = label12;
		array38[1] = verticalStackLayout10;
		array38[2] = border7;
		array38[3] = grid5;
		array38[4] = grid7;
		array38[5] = upscalePage;
		object service37;
		xamlServiceProvider37.Add(typeFromHandle73, service37 = new SimpleValueTargetProvider(array38, Label.TextColorProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider37.Add(typeof(IReferenceProvider), service37);
		Type? typeFromHandle74 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver37 = new XmlNamespaceResolver();
		xmlNamespaceResolver37.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver37.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver37.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider37.Add(typeFromHandle74, new XamlTypeResolver(xmlNamespaceResolver37, typeof(UpscalePage).Assembly));
		xamlServiceProvider37.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(171, 28)));
		object obj37 = ((IMarkupExtension)staticResourceExtension34).ProvideValue((IServiceProvider)xamlServiceProvider37);
		label12.SetValue(Label.TextColorProperty, (obj37 == null || !typeof(BindingBase).IsAssignableFrom(obj37.GetType())) ? obj37 : obj37);
		label12.SetValue(Label.FontSizeProperty, 13.0);
		label12.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		verticalStackLayout10.Children.Add(label12);
		grid4.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)));
		grid4.SetValue(Grid.ColumnSpacingProperty, 10.0);
		button5.SetValue(Button.TextProperty, "取消");
		staticResourceExtension35.Key = "DlgGhostBtn";
		XamlServiceProvider xamlServiceProvider38 = new XamlServiceProvider();
		Type? typeFromHandle75 = typeof(IProvideValueTarget);
		object[] array39 = new object[0 + 7];
		array39[0] = button5;
		array39[1] = grid4;
		array39[2] = verticalStackLayout10;
		array39[3] = border7;
		array39[4] = grid5;
		array39[5] = grid7;
		array39[6] = upscalePage;
		object service38;
		xamlServiceProvider38.Add(typeFromHandle75, service38 = new SimpleValueTargetProvider(array39, VisualElement.StyleProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider38.Add(typeof(IReferenceProvider), service38);
		Type? typeFromHandle76 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver38 = new XmlNamespaceResolver();
		xmlNamespaceResolver38.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver38.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver38.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider38.Add(typeFromHandle76, new XamlTypeResolver(xmlNamespaceResolver38, typeof(UpscalePage).Assembly));
		xamlServiceProvider38.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(173, 43)));
		object obj38 = ((IMarkupExtension)staticResourceExtension35).ProvideValue((IServiceProvider)xamlServiceProvider38);
		button5.SetValue(VisualElement.StyleProperty, (obj38 == null || !typeof(BindingBase).IsAssignableFrom(obj38.GetType())) ? obj38 : obj38);
		button5.Clicked += upscalePage.StopCancel_Clicked;
		grid4.Children.Add(button5);
		button6.SetValue(Grid.ColumnProperty, 1);
		button6.SetValue(Button.TextProperty, "确定");
		staticResourceExtension36.Key = "DangerBtn";
		XamlServiceProvider xamlServiceProvider39 = new XamlServiceProvider();
		Type? typeFromHandle77 = typeof(IProvideValueTarget);
		object[] array40 = new object[0 + 7];
		array40[0] = button6;
		array40[1] = grid4;
		array40[2] = verticalStackLayout10;
		array40[3] = border7;
		array40[4] = grid5;
		array40[5] = grid7;
		array40[6] = upscalePage;
		object service39;
		xamlServiceProvider39.Add(typeFromHandle77, service39 = new SimpleValueTargetProvider(array40, VisualElement.StyleProperty, new NameScope[8] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider39.Add(typeof(IReferenceProvider), service39);
		Type? typeFromHandle78 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver39 = new XmlNamespaceResolver();
		xmlNamespaceResolver39.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver39.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver39.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider39.Add(typeFromHandle78, new XamlTypeResolver(xmlNamespaceResolver39, typeof(UpscalePage).Assembly));
		xamlServiceProvider39.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(175, 59)));
		object obj39 = ((IMarkupExtension)staticResourceExtension36).ProvideValue((IServiceProvider)xamlServiceProvider39);
		button6.SetValue(VisualElement.StyleProperty, (obj39 == null || !typeof(BindingBase).IsAssignableFrom(obj39.GetType())) ? obj39 : obj39);
		button6.SetValue(VisualElement.HeightRequestProperty, 44.0);
		button6.SetValue(Button.CornerRadiusProperty, 10);
		button6.SetValue(Button.FontSizeProperty, 15.0);
		button6.Clicked += upscalePage.StopOk_Clicked;
		grid4.Children.Add(button6);
		verticalStackLayout10.Children.Add(grid4);
		border7.SetValue(Border.ContentProperty, verticalStackLayout10);
		grid5.Children.Add(border7);
		grid7.Children.Add(grid5);
		grid6.SetValue(Grid.RowProperty, 0);
		grid6.SetValue(Grid.RowSpanProperty, 5);
		grid6.SetValue(VisualElement.IsVisibleProperty, new VisibilityConverter().ConvertFromInvariantString("False"));
		staticResourceExtension37.Key = "OverlayMask";
		XamlServiceProvider xamlServiceProvider40 = new XamlServiceProvider();
		Type? typeFromHandle79 = typeof(IProvideValueTarget);
		object[] array41 = new object[0 + 3];
		array41[0] = grid6;
		array41[1] = grid7;
		array41[2] = upscalePage;
		object service40;
		xamlServiceProvider40.Add(typeFromHandle79, service40 = new SimpleValueTargetProvider(array41, VisualElement.BackgroundColorProperty, new NameScope[4] { nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider40.Add(typeof(IReferenceProvider), service40);
		Type? typeFromHandle80 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver40 = new XmlNamespaceResolver();
		xmlNamespaceResolver40.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver40.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver40.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider40.Add(typeFromHandle80, new XamlTypeResolver(xmlNamespaceResolver40, typeof(UpscalePage).Assembly));
		xamlServiceProvider40.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(185, 15)));
		object obj40 = ((IMarkupExtension)staticResourceExtension37).ProvideValue((IServiceProvider)xamlServiceProvider40);
		grid6.SetValue(VisualElement.BackgroundColorProperty, (obj40 == null || !typeof(BindingBase).IsAssignableFrom(obj40.GetType())) ? obj40 : obj40);
		tapGestureRecognizer3.Tapped += upscalePage.ResultOverlay_Tapped;
		grid6.GestureRecognizers.Add(tapGestureRecognizer3);
		staticResourceExtension38.Key = "CardBg";
		XamlServiceProvider xamlServiceProvider41 = new XamlServiceProvider();
		Type? typeFromHandle81 = typeof(IProvideValueTarget);
		object[] array42 = new object[0 + 4];
		array42[0] = border8;
		array42[1] = grid6;
		array42[2] = grid7;
		array42[3] = upscalePage;
		object service41;
		xamlServiceProvider41.Add(typeFromHandle81, service41 = new SimpleValueTargetProvider(array42, VisualElement.BackgroundColorProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider41.Add(typeof(IReferenceProvider), service41);
		Type? typeFromHandle82 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver41 = new XmlNamespaceResolver();
		xmlNamespaceResolver41.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver41.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver41.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider41.Add(typeFromHandle82, new XamlTypeResolver(xmlNamespaceResolver41, typeof(UpscalePage).Assembly));
		xamlServiceProvider41.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(189, 21)));
		object obj41 = ((IMarkupExtension)staticResourceExtension38).ProvideValue((IServiceProvider)xamlServiceProvider41);
		border8.SetValue(VisualElement.BackgroundColorProperty, (obj41 == null || !typeof(BindingBase).IsAssignableFrom(obj41.GetType())) ? obj41 : obj41);
		staticResourceExtension39.Key = "CardBorder";
		XamlServiceProvider xamlServiceProvider42 = new XamlServiceProvider();
		Type? typeFromHandle83 = typeof(IProvideValueTarget);
		object[] array43 = new object[0 + 4];
		array43[0] = border8;
		array43[1] = grid6;
		array43[2] = grid7;
		array43[3] = upscalePage;
		object service42;
		xamlServiceProvider42.Add(typeFromHandle83, service42 = new SimpleValueTargetProvider(array43, Border.StrokeProperty, new NameScope[5] { nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider42.Add(typeof(IReferenceProvider), service42);
		Type? typeFromHandle84 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver42 = new XmlNamespaceResolver();
		xmlNamespaceResolver42.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver42.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver42.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider42.Add(typeFromHandle84, new XamlTypeResolver(xmlNamespaceResolver42, typeof(UpscalePage).Assembly));
		xamlServiceProvider42.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(189, 63)));
		object obj42 = ((IMarkupExtension)staticResourceExtension39).ProvideValue((IServiceProvider)xamlServiceProvider42);
		border8.SetValue(Border.StrokeProperty, (obj42 == null || !typeof(BindingBase).IsAssignableFrom(obj42.GetType())) ? obj42 : obj42);
		border8.SetValue(Border.StrokeThicknessProperty, 1.0);
		border8.SetValue(Border.StrokeShapeProperty, new RoundRectangle
		{
			CornerRadius = new CornerRadius(18.0, 18.0, 18.0, 18.0)
		});
		border8.SetValue(Border.PaddingProperty, new Thickness(16.0));
		border8.SetValue(View.MarginProperty, new Thickness(16.0));
		border8.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		verticalStackLayout11.SetValue(StackBase.SpacingProperty, 12.0);
		label13.SetValue(Label.TextProperty, "");
		DesignV2.BindText(label13, "TextPrimary");
		label13.SetValue(Label.FontSizeProperty, DesignV2.FontTitle);
		label13.SetValue(Label.FontAttributesProperty, FontAttributes.Bold);
		verticalStackLayout11.Children.Add(label13);
		label14.SetValue(Label.TextProperty, "");
		staticResourceExtension40.Key = "TextBody";
		XamlServiceProvider xamlServiceProvider43 = new XamlServiceProvider();
		Type? typeFromHandle85 = typeof(IProvideValueTarget);
		object[] array44 = new object[0 + 6];
		array44[0] = label14;
		array44[1] = verticalStackLayout11;
		array44[2] = border8;
		array44[3] = grid6;
		array44[4] = grid7;
		array44[5] = upscalePage;
		object service43;
		xamlServiceProvider43.Add(typeFromHandle85, service43 = new SimpleValueTargetProvider(array44, Label.TextColorProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider43.Add(typeof(IReferenceProvider), service43);
		Type? typeFromHandle86 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver43 = new XmlNamespaceResolver();
		xmlNamespaceResolver43.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver43.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver43.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider43.Add(typeFromHandle86, new XamlTypeResolver(xmlNamespaceResolver43, typeof(UpscalePage).Assembly));
		xamlServiceProvider43.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(195, 55)));
		object obj43 = ((IMarkupExtension)staticResourceExtension40).ProvideValue((IServiceProvider)xamlServiceProvider43);
		label14.SetValue(Label.TextColorProperty, (obj43 == null || !typeof(BindingBase).IsAssignableFrom(obj43.GetType())) ? obj43 : obj43);
		label14.SetValue(Label.FontSizeProperty, 13.0);
		label14.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		verticalStackLayout11.Children.Add(label14);
		button7.SetValue(Button.TextProperty, "确定");
		staticResourceExtension41.Key = "DlgBtn";
		XamlServiceProvider xamlServiceProvider44 = new XamlServiceProvider();
		Type? typeFromHandle87 = typeof(IProvideValueTarget);
		object[] array45 = new object[0 + 6];
		array45[0] = button7;
		array45[1] = verticalStackLayout11;
		array45[2] = border8;
		array45[3] = grid6;
		array45[4] = grid7;
		array45[5] = upscalePage;
		object service44;
		xamlServiceProvider44.Add(typeFromHandle87, service44 = new SimpleValueTargetProvider(array45, VisualElement.StyleProperty, new NameScope[7] { nameScope, nameScope, nameScope, nameScope, nameScope, nameScope, nameScope }, notused: false));
		xamlServiceProvider44.Add(typeof(IReferenceProvider), service44);
		Type? typeFromHandle88 = typeof(IXamlTypeResolver);
		XmlNamespaceResolver xmlNamespaceResolver44 = new XmlNamespaceResolver();
		xmlNamespaceResolver44.Add("", "http://schemas.microsoft.com/dotnet/2021/maui");
		xmlNamespaceResolver44.Add("x", "http://schemas.microsoft.com/winfx/2009/xaml");
		xmlNamespaceResolver44.Add("controls", "clr-namespace:ALHProMobile.Controls");
		xamlServiceProvider44.Add(typeFromHandle88, new XamlTypeResolver(xmlNamespaceResolver44, typeof(UpscalePage).Assembly));
		xamlServiceProvider44.Add(typeof(IXmlLineInfoProvider), new XmlLineInfoProvider(new XmlLineInfo(197, 60)));
		object obj44 = ((IMarkupExtension)staticResourceExtension41).ProvideValue((IServiceProvider)xamlServiceProvider44);
		button7.SetValue(VisualElement.StyleProperty, (obj44 == null || !typeof(BindingBase).IsAssignableFrom(obj44.GetType())) ? obj44 : obj44);
		button7.Clicked += upscalePage.ResultOkBtn_Clicked;
		verticalStackLayout11.Children.Add(button7);
		border8.SetValue(Border.ContentProperty, verticalStackLayout11);
		grid6.Children.Add(border8);
		grid7.Children.Add(grid6);

		// ══════════════════════════════════════════════════════════════════
		// Design V2 极简布局 + 双主题自适应 + 底部悬空条穿透布局
		// 统一规范：页边距 16 / 卡片内边距 16 / 卡片间距 12 / 圆角 18 / 行高 ≥ 48
		// ══════════════════════════════════════════════════════════════════

		DesignV2.BindBg(upscalePage, "AppBg");
		DesignV2.BindBg(grid7, "AppBg");
		grid7.SetValue(Grid.RowDefinitionsProperty, new RowDefinitionCollection(
			new RowDefinition(GridLength.Auto),
			new RowDefinition(GridLength.Star)));
		grid7.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(0.0));
		grid7.SetValue(Grid.RowSpacingProperty, 8.0);

		// —— 1. 顶部固定品牌页头（左右 16dp、顶 12dp，与 4 个主 Tab 0px 跳动） ——
		verticalStackLayout.SetValue(StackBase.SpacingProperty, 0.0);
		verticalStackLayout.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(16.0, 12.0, 16.0, 0.0));

		// —— 2. 顶部「选择照片」互动大卡片（雾蓝徽章 + 品牌色线稿图标 + 纯格式副标题 + 引导箭头） ——
		button.SetValue(VisualElement.IsVisibleProperty, false);
		button.SetValue(VisualElement.HeightRequestProperty, 0.0);
		Image uploadIcon = new Image();
		uploadIcon.StyleId = "ALHAccentIcon";
		uploadIcon.SetValue(Image.SourceProperty, ImageSource.FromFile("icon_upload.png"));
		uploadIcon.SetValue(VisualElement.WidthRequestProperty, 22.0);
		uploadIcon.SetValue(VisualElement.HeightRequestProperty, 22.0);
		uploadIcon.SetValue(Image.AspectProperty, Aspect.AspectFit);
		uploadIcon.SetValue(View.HorizontalOptionsProperty, LayoutOptions.Center);
		uploadIcon.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		uploadIcon.SetValue(View.InputTransparentProperty, true);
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

		Label pickTitle = new Label();
		pickTitle.SetValue(Label.TextProperty, "选择照片");
		pickTitle.SetValue(Label.FontSizeProperty, 15.0);
		DesignV2.BindText(pickTitle, "TextPrimary");
		pickTitle.SetValue(Label.FontAttributesProperty, FontAttributes.Bold);
		pickTitle.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		Label pickHint = new Label();
		pickHint.SetValue(Label.TextProperty, PickHintDefault);
		pickHint.SetValue(Label.FontSizeProperty, DesignV2.FontCaption);
		DesignV2.BindText(pickHint, "TextTertiary");
		pickHint.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		upscalePage._pickHint = pickHint;
		VerticalStackLayout pickText = new VerticalStackLayout();
		pickText.SetValue(StackBase.SpacingProperty, 3.0);
		pickText.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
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

		Grid pickGrid = new Grid();
		pickGrid.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(
			new ColumnDefinition(GridLength.Auto),
			new ColumnDefinition(GridLength.Star),
			new ColumnDefinition(GridLength.Auto)));
		pickGrid.SetValue(Grid.ColumnSpacingProperty, 14.0);
		pickGrid.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		pickGrid.Children.Add(uploadBadge);
		Grid.SetColumn(pickText, 1);
		pickGrid.Children.Add(pickText);
		Grid.SetColumn(pickArrow, 2);
		pickGrid.Children.Add(pickArrow);

		Border pickCard = new Border();
		pickCard.SetValue(VisualElement.MinimumHeightRequestProperty, 80.0);
		pickCard.SetValue(Border.PaddingProperty, new Thickness(DesignV2.CardInset, DesignV2.Space16));
		DesignV2.BindCardTheme(pickCard, 18.0);
		pickCard.SetValue(Border.ContentProperty, pickGrid);
		pickCard.SetValue(SemanticProperties.DescriptionProperty, "选择照片");
		pickCard.SetValue(SemanticProperties.HintProperty, "打开系统相册选择一张或多张照片");
		TapGestureRecognizer pickTap = new TapGestureRecognizer();
		pickTap.Tapped += upscalePage.PickCard_Tapped;
		pickCard.GestureRecognizers.Add(pickTap);
		_pickCard = pickCard;
		button.PropertyChanged += upscalePage.PickBtn_PropertyChanged;
		pickCard.SetValue(VisualElement.OpacityProperty, (button.IsEnabled ? 1.0 : 0.5));

		// —— 3. 照片列表卡（空态自动隐藏，不制造冗余大空框；选图后立即展开） ——
		DesignV2.BindCardTheme(border, 18.0);
		border.SetValue(Border.PaddingProperty, new Thickness(DesignV2.CardInset, DesignV2.Space16));
		border.SetValue(VisualElement.IsVisibleProperty, false);
		border.SetValue(VisualElement.HeightRequestProperty, 120.0);
		collectionView.SetValue(View.MarginProperty, new Thickness(0.0));
		collectionView.ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem;
		label2.SetValue(Label.TextProperty, "还没有照片\n点上面的「选择照片」开始");
		label2.SetValue(Label.FontSizeProperty, DesignV2.FontBody);
		DesignV2.BindText(label2, "TextTertiary");
		label2.SetValue(Label.LineHeightProperty, 1.45);
		activityIndicator.SetDynamicResource(ActivityIndicator.ColorProperty, "Primary");

		// —— 4. 参数区：无冗余分隔线卡片 + 统一左标/全宽分段槽 ——
		// 卡 1「放大设置」：超分模型 / 输出倍率 / 糊图修复 / 降噪（分组标题置卡外，卡内纯靠呼吸留白分层）
		DressAsDv2Card(border2);
		verticalStackLayout4.Children.Clear();
		border3.SetValue(Border.ContentProperty, null);
		verticalStackLayout3.Children.Clear();
		verticalStackLayout3.SetValue(StackBase.SpacingProperty, 12.0);

		VerticalStackLayout MakeField(Label fieldTitle, View control, View? extra = null)
		{
			ApplySectionLabel(fieldTitle);
			VerticalStackLayout g = new VerticalStackLayout { Spacing = 6.0 };
			g.Children.Add(fieldTitle);
			g.Children.Add(control);
			if (extra != null) g.Children.Add(extra);
			return g;
		}

		label3.SetValue(Label.TextProperty, "超分模型");
		verticalStackLayout3.Children.Add(MakeField(label3, pillGroup));

		label4.SetValue(Label.TextProperty, "输出倍率");
		verticalStackLayout3.Children.Add(MakeField(label4, pillGroup2));

		Label blurLabel = new Label();
		blurLabel.SetValue(Label.TextProperty, "糊图修复");
		PillGroup blurPills = new PillGroup();
		blurPills.HorizontalOptions = LayoutOptions.Fill;
		upscalePage.BlurRepairPills = blurPills;
		Label blurHintLabel = new Label();
		blurHintLabel.SetValue(Label.TextProperty, BlurHintDefault);
		blurHintLabel.IsVisible = false;
		blurHintLabel.SetValue(Label.FontSizeProperty, DesignV2.FontCaption);
		DesignV2.BindText(blurHintLabel, "TextTertiary");
		blurHintLabel.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		blurHintLabel.SetValue(Label.LineHeightProperty, 1.35);
		blurHintLabel.SetValue(Label.MaxLinesProperty, 4);
		blurHintLabel.SetValue(View.MarginProperty, new Thickness(0.0, 2.0, 0.0, 0.0));
		upscalePage._blurHintLabel = blurHintLabel;
		verticalStackLayout3.Children.Add(MakeField(blurLabel, blurPills, blurHintLabel));

		label5.SetValue(Label.TextProperty, "降噪");
		verticalStackLayout3.Children.Add(MakeField(label5, pillGroup3));
		border2.SetValue(Border.ContentProperty, verticalStackLayout3);

		// 卡 2「画质增强与导出」：前 3 条滑杆常驻 + 「更多增强参数 ›」弹性折叠 + 统一全宽导出格式
		DressAsDv2Card(border4);
		verticalStackLayout5.Children.Clear();
		verticalStackLayout5.SetValue(StackBase.SpacingProperty, 12.0);
		SlideRow[] allSliders = new SlideRow[6] { slideRow, slideRow2, slideRow3, slideRow4, slideRow5, slideRow6 };
		foreach (SlideRow sliderRow in allSliders)
		{
			sliderRow.SetValue(VisualElement.MinimumHeightRequestProperty, 48.0);
		}
		verticalStackLayout5.Children.Add(slideRow);
		verticalStackLayout5.Children.Add(slideRow2);
		verticalStackLayout5.Children.Add(slideRow3);
		Label moreText = new Label();
		moreText.SetValue(Label.TextProperty, "更多增强参数");
		ApplySectionLabel(moreText);
		Label moreChevron = new Label();
		moreChevron.SetValue(Label.TextProperty, "›");
		moreChevron.SetValue(Label.FontSizeProperty, 17.0);
		DesignV2.BindText(moreChevron, "TextTertiary");
		moreChevron.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		moreChevron.SetValue(View.HorizontalOptionsProperty, LayoutOptions.End);
		Grid moreGrid = new Grid();
		moreGrid.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
		moreGrid.SetValue(Grid.ColumnSpacingProperty, 8.0);
		moreGrid.Children.Add(moreText);
		Grid.SetColumn(moreChevron, 1);
		moreGrid.Children.Add(moreChevron);
		Border moreRow = new Border();
		moreRow.SetValue(VisualElement.HeightRequestProperty, 48.0);
		moreRow.SetValue(VisualElement.MinimumHeightRequestProperty, 48.0);
		moreRow.SetValue(Border.StrokeThicknessProperty, 0.0);
		moreRow.SetValue(Border.PaddingProperty, new Thickness(0.0));
		moreRow.SetValue(VisualElement.BackgroundColorProperty, Colors.Transparent);
		moreRow.SetValue(Border.ContentProperty, moreGrid);
		TapGestureRecognizer moreTap = new TapGestureRecognizer();
		moreTap.Tapped += upscalePage.ToggleMoreParams_Tapped;
		moreRow.GestureRecognizers.Add(moreTap);
		moreRow.SetValue(SemanticProperties.DescriptionProperty, "更多增强参数，已收起，点按展开");
		moreRow.SetValue(SemanticProperties.HintProperty, "展开或收起去雾、细节、去模糊三个滑杆");
		upscalePage._moreToggleRow = moreRow;
		VerticalStackLayout morePanel = new VerticalStackLayout();
		morePanel.SetValue(StackBase.SpacingProperty, 4.0);
		morePanel.SetValue(VisualElement.IsVisibleProperty, false);
		morePanel.Children.Add(slideRow4);
		morePanel.Children.Add(slideRow5);
		morePanel.Children.Add(slideRow6);
		_moreParamsPanel = morePanel;
		_moreParamsChevron = moreChevron;
		verticalStackLayout5.Children.Add(moreRow);
		verticalStackLayout5.Children.Add(morePanel);

		border5.SetValue(Border.ContentProperty, null);
		grid2.Children.Clear();
		label7.SetValue(Label.TextProperty, "导出格式");
		verticalStackLayout5.Children.Add(MakeField(label7, pillGroup4));
		border4.SetValue(Border.ContentProperty, verticalStackLayout5);

		// —— 5. 运行日志：默认折叠成一行「运行日志 ›」，点开 104dp ——
		DesignV2.BindCardTheme(border6, 18.0);
		border6.SetValue(Border.PaddingProperty, new Thickness(DesignV2.CardInset, DesignV2.Space16));
		border6.SetValue(VisualElement.HeightRequestProperty, 136.0);
		scrollView.SetValue(VisualElement.HeightRequestProperty, 104.0);
		label8.SetValue(Label.FontSizeProperty, DesignV2.FontCaption);
		DesignV2.BindText(label8, "TextTertiary");
		Label logTitle = new Label();
		logTitle.SetValue(Label.TextProperty, "运行日志");
		ApplySectionLabel(logTitle);
		Label logChevron = new Label();
		logChevron.SetValue(Label.TextProperty, "›");
		logChevron.SetValue(Label.FontSizeProperty, 17.0);
		DesignV2.BindText(logChevron, "TextTertiary");
		logChevron.SetValue(View.VerticalOptionsProperty, LayoutOptions.Center);
		logChevron.SetValue(View.HorizontalOptionsProperty, LayoutOptions.End);
		Grid logHeader = new Grid();
		logHeader.SetValue(Grid.ColumnDefinitionsProperty, new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)));
		logHeader.SetValue(Grid.ColumnSpacingProperty, 8.0);
		logHeader.Children.Add(logTitle);
		Grid.SetColumn(logChevron, 1);
		logHeader.Children.Add(logChevron);
		Border logToggle = new Border();
		logToggle.SetValue(VisualElement.HeightRequestProperty, 48.0);
		logToggle.SetValue(VisualElement.MinimumHeightRequestProperty, 48.0);
		logToggle.SetValue(Border.StrokeThicknessProperty, 0.0);
		logToggle.SetValue(Border.PaddingProperty, new Thickness(DesignV2.CardInset, 0.0));
		logToggle.SetValue(VisualElement.BackgroundColorProperty, Colors.Transparent);
		logToggle.Shadow = null;
		logToggle.SetValue(Border.ContentProperty, logHeader);
		logToggle.SetValue(VisualElement.IsVisibleProperty, false);
		TapGestureRecognizer logTap = new TapGestureRecognizer();
		logTap.Tapped += upscalePage.LogToggle_Tapped;
		logToggle.GestureRecognizers.Add(logTap);
		upscalePage._logToggleRow = logToggle;
		upscalePage._logChevron = logChevron;
		upscalePage.UpdateLogToggleSemantics();
		border6.PropertyChanged += upscalePage.LogBox_PropertyChanged;

		// —— 6. 主操作区与进度区（并入统一滚动流，统一避让底部导航） ——
		verticalStackLayout7.SetValue(StackBase.SpacingProperty, DesignV2.Space8);
		DesignV2.ApplyPrimaryButton(button2, DesignV2.HeightButton, DesignV2.FontButton);
		label9.SetValue(Label.FontSizeProperty, DesignV2.FontCaption);
		DesignV2.BindText(label9, "TextTertiary");
		label9.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		label9.SetValue(Label.MaxLinesProperty, 2);

		verticalStackLayout9.SetValue(StackBase.SpacingProperty, DesignV2.Space8);
		progressBar.SetValue(VisualElement.BackgroundColorProperty, Colors.Transparent);
		progressBar.SetDynamicResource(ProgressBar.ProgressColorProperty, "Primary");
		progressBar.SetValue(VisualElement.HeightRequestProperty, 6.0);
		label10.SetValue(Label.FontSizeProperty, DesignV2.FontCaption);
		DesignV2.BindText(label10, "TextSecondary");
		label10.SetValue(Label.LineBreakModeProperty, LineBreakMode.WordWrap);
		label10.SetValue(Label.MaxLinesProperty, 4);
		DesignV2.ApplySecondaryButton(button3);
		DesignV2.ApplyDangerButton(button4);
		grid3.SetValue(Grid.ColumnSpacingProperty, 10.0);

		// 从 grid7 移除旧行并统一编排进 ParamScroll（scrollView2）
		grid7.Children.Remove(border);
		grid7.Children.Remove(verticalStackLayout7);
		grid7.Children.Remove(verticalStackLayout9);

		scrollView2.SetValue(Grid.RowProperty, 1);
		scrollView2.SetValue(ScrollView.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Never);

		verticalStackLayout6.Children.Clear();
		verticalStackLayout6.SetValue(StackBase.SpacingProperty, DesignV2.Space12);
		verticalStackLayout6.SetValue(Microsoft.Maui.Controls.Layout.PaddingProperty, new Thickness(16.0, 4.0, 16.0, DesignV2.FloatingBarBottomPadding));
		BrandHeader.FloatOver(grid7, verticalStackLayout, scrollView2, verticalStackLayout6);
		verticalStackLayout6.Children.Add(pickCard);
		verticalStackLayout6.Children.Add(border);
		verticalStackLayout6.Children.Add(MakeSectionHeader("放大设置"));
		verticalStackLayout6.Children.Add(border2);
		verticalStackLayout6.Children.Add(MakeSectionHeader("画质增强与导出"));
		verticalStackLayout6.Children.Add(border4);
		verticalStackLayout6.Children.Add(verticalStackLayout7);
		verticalStackLayout6.Children.Add(verticalStackLayout9);
		verticalStackLayout6.Children.Add(logToggle);
		verticalStackLayout6.Children.Add(border6);
		boxView.SetValue(VisualElement.IsVisibleProperty, false);
		boxView.SetValue(VisualElement.HeightRequestProperty, 0.0);

		// —— 7. 弹层统一为双主题卡片质感（遮罩避让悬空条） ——
		grid5.SetValue(Grid.RowProperty, 0);
		grid5.SetValue(Grid.RowSpanProperty, 2);
		DesignV2.BindBg(grid5, "OverlayMask");
		DesignV2.BindCardTheme(border7, 18.0);
		border7.SetValue(Border.PaddingProperty, new Thickness(DesignV2.CardInset, DesignV2.Space16));
		border7.SetValue(View.MarginProperty, new Thickness(DesignV2.CardInset, DesignV2.Space16));
		label11.SetValue(Label.FontSizeProperty, DesignV2.FontTitle);
		DesignV2.BindText(label11, "TextPrimary");
		label12.SetValue(Label.FontSizeProperty, DesignV2.FontBody);
		DesignV2.BindText(label12, "TextSecondary");
		DesignV2.ApplySecondaryButton(button5);
		DesignV2.ApplyDangerButton(button6);

		grid6.SetValue(Grid.RowProperty, 0);
		grid6.SetValue(Grid.RowSpanProperty, 2);
		DesignV2.BindBg(grid6, "OverlayMask");
		DesignV2.BindCardTheme(border8, 18.0);
		border8.SetValue(Border.PaddingProperty, new Thickness(DesignV2.CardInset, DesignV2.Space16));
		border8.SetValue(View.MarginProperty, new Thickness(DesignV2.CardInset, DesignV2.Space16));
		label13.SetValue(Label.FontSizeProperty, DesignV2.FontTitle);
		DesignV2.BindText(label13, "TextPrimary");
		label14.SetValue(Label.FontSizeProperty, DesignV2.FontBody);
		DesignV2.BindText(label14, "TextSecondary");
		DesignV2.ApplyPrimaryButton(button7);

		upscalePage.SetValue(ContentPage.ContentProperty, grid7);
	}
}
