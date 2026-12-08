using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly string[] ReferenceSheets = ["Data O'Brien", "Main", "Other", "First", "Last"];

    [Theory]
    [InlineData("of:=SUM([.A1:.B1])", "SUM(A1:B1)")]
    [InlineData("of:=MEDIAN([.A1:.B1];-2;TRUE();\"3\")", "MEDIAN(A1:B1,-2,TRUE(),\"3\")")]
    [InlineData("of:=MEDIAN([.A1]~[.B1];[.C1])", "MEDIAN((A1,B1),C1)")]
    [InlineData("of:=MEDIAN(([.A1]~[.B1]);[.C1])", "MEDIAN((A1,B1),C1)")]
    [InlineData("of:=MEDIAN([.$A:.$C])", "MEDIAN($A:$C)")]
    [InlineData("of:=MEDIAN([.$1:.$3])", "MEDIAN($1:$3)")]
    [InlineData("of:=MEDIAN([$First.$A$1:$Last.$B$2])", "MEDIAN('First:Last'!$A$1:$B$2)")]
    [InlineData("of:=IF([.$A1]>0;ROUND(3.14159;2);-4*2%)", "IF(IF(ISLOGICAL($A1),N($A1),$A1)>0,ROUND(3.14159,2),-4*2%)")]
    [InlineData("of:=2^3^2", "2^3^2")]
    [InlineData("of:= ( 1 + .5e+2 ) * --4", "(1+0.5e+2)*--4")]
    [InlineData("of:=CONCATENATE(\"a;[.A1]~!\";\"say \"\"yes\"\"\")", "CONCATENATE(\"a;[.A1]~!\",\"say \"\"yes\"\"\")")]
    [InlineData("of:=SUM([.A1]~[.B1];[.C1])", "SUM((A1,B1),C1)")]
    [InlineData("of:=SUM(([.A1]~[.B1]);[.C1])", "SUM((A1,B1),C1)")]
    [InlineData("of:=SUM([.A1:.C3]![.B1:.B4])", "SUM(A1:C3 B1:B4)")]
    [InlineData("of:=IF(TRUE();;)", "IF(TRUE(),,)")]
    [InlineData("of:=NoW()+today()", "NOW()+TODAY()")]
    [InlineData("of:=iFnA([.A1];\"missing\")", "_xlfn.IFNA(A1,\"missing\")")]
    [InlineData("of:=error.type([.A1]![.A2])", "ERROR.TYPE(A1 A2)")]
    [InlineData("of:=ERROR.TYPE(LOG(;))", "ERROR.TYPE(0)")]
    [InlineData("of:=ERROR.TYPE(IFNA(LOG(;);1/0))", "ERROR.TYPE(_xlfn.IFNA(0,1/0))")]
    [InlineData("of:=n((SUM([.A1:.B2])))", "N(SUM(A1:B2))")]
    [InlineData("of:=t(OperandCell)", "T(OperandCell)")]
    [InlineData("of:=ISFORMULA(TargetCell)", "IFERROR(_xlfn.ISFORMULA(TargetCell),FALSE())")]
    [InlineData("of:=ISFORMULA(NA())", "ISREF(NA())")]
    [InlineData("of:=ISREF([.A1:.C3]![.B1:.B4])", "ISREF(A1:C3 B1:B4)")]
    [InlineData("of:=ISREF([.A1]~[.B1:.B2])", "ISREF((A1,B1:B2))")]
    [InlineData("""of:=uNiCoDe(("🧮tail"))+UNICODE("é")""", """_xlfn.UNICODE("🧮tail")+_xlfn.UNICODE("é")""")]
    [InlineData("""of:=com.microsoft.ifs(SUM([.A2:.A5])>1;"first";TRUE();"otherwise")""", """_xlfn.IFS(SUM(A2:A5)>1,"first",TRUE(),"otherwise")""")]
    [InlineData("""of:=COM.MICROSOFT.SWITCH(COM.MICROSOFT.TEXTJOIN("";TRUE();[.A2:.A5]);"yes";1;0)""", """_xlfn.SWITCH(_xlfn.TEXTJOIN("",TRUE(),A2:A5),"yes",1,0)""")]
    [InlineData("of:=COM.MICROSOFT.IFS(;1;TRUE();2)", "_xlfn.IFS(0=1,1,TRUE(),2)")]
    [InlineData("of:=com.microsoft.textjoin([.A5:.B5];[.D1];[.A1:.B3];\" tail\")", "_xlfn.TEXTJOIN(A5:B5,D1,A1:B3,\" tail\")")]
    [InlineData("of:=com.microsoft.concat([.$A:.$C];[.$2:.$3];NamedText)", "_xlfn.CONCAT($A:$C,$2:$3,NamedText)")]
    [InlineData("of:=coth([.A1]+2)", "_xlfn.LET(_xlpm.coth.x,(A1+2)*1,IF(_xlpm.coth.x=0,#NUM!,1/TANH(_xlpm.coth.x)))")]
    [InlineData("of:=degrees(ACOT(SUM([.A1:.B2])))", "DEGREES(_xlfn.ACOT(SUM(A1:B2)))")]
    [InlineData("of:=IFERROR([#REF!];#N/A)", "IFERROR(INDEX(0,2,1),#N/A)")]
    [InlineData("""of:=IFERROR(#REF!;"keep #REF!")""", """IFERROR(INDEX(0,2,1),"keep #REF!")""")]
    [InlineData("of:=SHEET([#REF!])", "ROW(IF(TRUE(),0))")]
    [InlineData("""of:=CELL("ADDRESS";[#REF!])""", "INDEX(0,2,1)")]
    [InlineData("of:=ROW(IFERROR([#REF!];[.B3]))", "ROW(B3)")]
    [InlineData("of:=SUM([.$A:.$C])", "SUM($A:$C)")]
    [InlineData("of:=SUM([.$1:.$3])", "SUM($1:$3)")]
    [InlineData("of:=SUM(INDEX([.B1:.B3];[.E1];1):INDEX([.B1:.B3];3;1))", "SUM(INDEX(B1:B3,E1,1):INDEX(B1:B3,3,1))")]
    [InlineData("of:=ROWS(INDEX([.B1:.C3]))", "ROWS(INDEX(B1:C3,0,0))")]
    [InlineData("of:=ISREF(INDEX([.B1:.C3]))", "ISREF(INDEX(B1:C3,0,0))")]
    [InlineData("""of:=CELL("CoL";[.B3:.D7])""", "COLUMN(INDEX(B3:D7,1,1))")]
    [InlineData("""of:=CELL("ROW";OFFSET([.B3];1;0;2;3))""", "ROW(INDEX(OFFSET(B3,1,0,2,3),1,1))")]
    [InlineData("""of:=CELL("COL";INDEX([.B3:.D7];0;2))""", "COLUMN(INDEX(INDEX(B3:D7,0,2),1,1))")]
    [InlineData("""of:=CELL("ROW")""", "ROW()")]
    [InlineData("""of:=CELL("ADDRESS")""", "ADDRESS(ROW(),COLUMN())")]
    [InlineData("""of:=CELL("TyPe")""", "\"v\"")]
    [InlineData("""of:=CELL("TYPE";[.B3])""",
        """IF(ISREF(B3),IF(AND(ROW(B3)=ROW(),COLUMN(B3)=COLUMN(),_xlfn.SHEET(B3)=_xlfn.SHEET()),"v",IF(ISBLANK(B3),"b",IF(ISTEXT(B3),"l","v"))),B3)""")]
    [InlineData("""of:=CELL("TYPE";[#REF!])""", "INDEX(0,2,1)")]
    [InlineData("""of:=CELL("COL";)""", "INDEX(0,2,1)")]
    [InlineData("of:=['Data O''Brien'.$B2]+[$Other.C$3]", "'Data O''Brien'!$B2+'Other'!C$3")]
    [InlineData("of:=SUM([$First.$A$1:$Last.$B$2])", "SUM('First:Last'!$A$1:$B$2)")]
    [InlineData("of:=ERROR.TYPE([$Absent.$A$1])", "ERROR.TYPE(INDEX(0,2,1))")]
    [InlineData("of:=ERROR.TYPE([$Absent.$A$1:.$A$2])", "ERROR.TYPE(#NAME?)")]
    [InlineData("of:=SUM([$First.$A$1:$Absent.$B$2])", "SUM(#NAME?)")]
    [InlineData("of:=SUM([.A1]~[$_OdsOoxOrdinals.$A1])", "SUM(INDEX(0,2,1))")]
    [InlineData("of:=SUM(([$Absent.$A1])~[.A1])", "SUM(INDEX(0,2,1))")]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.base;N([$Other.$C$3]);_xlpm.base*2)",
        "_xlfn.LET(_xlpm.base,N('Other'!$C$3),_xlpm.base*2)")]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.net;N([.B2]);_xlpm.tax;_xlpm.net*0.25;_xlpm.net+_xlpm.tax)",
        "_xlfn.LET(_xlpm.net,N(B2),_xlpm.tax,_xlpm.net*0.25,_xlpm.net+_xlpm.tax)")]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.net;N([.B2]);_xlpm.fee;N([.C2]);42)",
        "_xlfn.LET(_xlpm.net,N(B2),_xlpm.fee,N(C2),42)")]
    [InlineData("of:=SUM(19;([.C3]~IF([.D2]>0;[.D4];[.E5])~[.C3]);23)",
        "IF(IF(ISLOGICAL(D2),N(D2),D2)>0,IFERROR(SUM(19,N(C3),N(D4),N(C3),23),SUM(19,(C3,D4,C3),23)),IFERROR(SUM(19,N(C3),N(E5),N(C3),23),SUM(19,(C3,E5,C3),23)))")]
    [InlineData("of:=SUM(IF(ISBLANK([.D2]);[.D4];[.E5])~[.C3])",
        "IF(ISBLANK(D2),IFERROR(SUM(N(D4),N(C3)),SUM((D4,C3))),IFERROR(SUM(N(E5),N(C3)),SUM((E5,C3))))")]
    [InlineData("of:=SUM([.C3]~IF(ISTEXT([.D2]);[.D4];[.E5]))",
        "IF(ISTEXT(D2),IFERROR(SUM(N(C3),N(D4)),SUM((C3,D4))),IFERROR(SUM(N(C3),N(E5)),SUM((C3,E5))))")]
    [InlineData("of:=SUM(IF(ISERROR([.D2]);[.D4];[.E5])~[.C3])",
        "IF(ISERROR(D2),IFERROR(SUM(N(D4),N(C3)),SUM((D4,C3))),IFERROR(SUM(N(E5),N(C3)),SUM((E5,C3))))")]
    [InlineData("of:=SUM(IF(ISNA([.D2]);[.D4];[.E5])~[.C3])",
        "IF(ISNA(D2),IFERROR(SUM(N(D4),N(C3)),SUM((D4,C3))),IFERROR(SUM(N(E5),N(C3)),SUM((E5,C3))))")]
    [InlineData("of:=SUM(IF(ISNUMBER([.D2]);[.D4];[.E5])~[.C3])", "SUM((IF(ISNUMBER(D2),D4,E5),C3))")]
    [InlineData("of:=SUM(IF(ISBLANK([.D2]+0);[.D4];[.E5])~[.C3])", "SUM((IF(ISBLANK(D2+0),D4,E5),C3))")]
    [InlineData("of:=SUM(IF([.D2];[.D4];[.E5])~[.C3])", "SUM((IF(D2,D4,E5),C3))")]
    [InlineData("of:=SUM(IF(TRUE();[.D4];[.E5])~[.C3];[.D2])", "SUM((IF(TRUE(),D4,E5),C3),D2)")]
    [InlineData("of:=SUM(IF(TRUE();[.D4];[.E5])~[.C3];)", "SUM((IF(TRUE(),D4,E5),C3),)")]
    [InlineData("of:=SUM(IF(TRUE();[$Other.$C$3];[$Absent.$E$5])~[$Other.$D$4])",
        "IF(TRUE(),IFERROR(SUM(N('Other'!$C$3),N('Other'!$D$4)),SUM(('Other'!$C$3,'Other'!$D$4))),INDEX(0,2,1))")]
    [InlineData("of:=SUM([$Other.$D$4]~IF(NA();[$Other.$C$3];[$Absent.$E$5]))",
        "IF(NA(),IFERROR(SUM(N('Other'!$D$4),N('Other'!$C$3)),SUM(('Other'!$D$4,'Other'!$C$3))),INDEX(0,2,1))")]
    [InlineData("of:=SUM(([.C3]~IF([.D2]>0;[.C3];[$Absent.$E$5])~[.D4]))",
        "IF(IF(ISLOGICAL(D2),N(D2),D2)>0,IFERROR(SUM(N(C3),N(C3),N(D4)),SUM((C3,C3,D4))),INDEX(0,2,1))")]
    [InlineData("of:=SUM(19;((IF(FALSE();[.C3];[$Absent.$E$5])~[.D4]));23)",
        "IF(FALSE(),IFERROR(SUM(19,N(C3),N(D4),23),SUM(19,(C3,D4),23)),INDEX(0,2,1))")]
    [InlineData("of:=SUM(-19;IF(TRUE();[.C3];[$Absent.$E$5])~[.D4];23)",
        "IF(TRUE(),IFERROR(SUM(-19,N(C3),N(D4),23),SUM(-19,(C3,D4),23)),INDEX(0,2,1))")]
    [InlineData("of:=IFERROR(SUM(IF(TRUE();[$Absent.$E$5];[.C3])~[.D4]);7)",
        "IFERROR(IF(TRUE(),INDEX(0,2,1),IFERROR(SUM(N(C3),N(D4)),SUM((C3,D4)))),7)")]
    [InlineData("of:=SUM(IF([.D2]>0;[.C3];[$Absent.$E$5])~[.D4])+SUM([.A1]~[.A2])",
        "IF(IF(ISLOGICAL(D2),N(D2),D2)>0,IFERROR(SUM(N(C3),N(D4)),SUM((C3,D4))),INDEX(0,2,1))+SUM((A1,A2))")]
    [InlineData("of:=ISREF([.A1]~[$Absent.$A1])", "ISREF(INDEX(0,2,1))")]
    [InlineData("of:=IFERROR([.A1]~[$Absent.$A1];7)", "IFERROR(INDEX(0,2,1),7)")]
    [InlineData("of:=SUM([$Absent.$A1]~[$Gone.$A1:.$A2])", "SUM(#NAME?)")]
    [InlineData("of:=SUM([#REF!]~[$Gone.$A1:.$A2])", "SUM(INDEX(0,2,1))")]
    [InlineData("of:=SUM([$Gone.$A1:.$A2]~[#REF!])", "SUM(#NAME?)")]
    [InlineData("of:=SUM([.A1]![$Gone.$A1:.$A2])", "SUM(#NAME?)")]
    [InlineData("of:=ROW([$Gone.$A1:.$A2])", "#NAME?")]
    [InlineData("of:=COLUMN(([.A1]~[$Gone.$A1:.$A2]))", "#NAME?")]
    [InlineData("of:=SHEET([$Gone.$A1:.$A2])", "#NAME?")]
    [InlineData("of:=AREAS(([.A1]~[$Absent.$A1]))", "INDEX(0,2,1)")]
    [InlineData("of:=SHEET([.A1]~[$Gone.$A1:.$A2])", "#NAME?")]
    [InlineData("of:=SHEETS([.A1]~[$Gone.$A1:.$A2])", "#NAME?")]
    [InlineData("""of:=CELL("CONTENTS";([.A1]~[$Gone.$A1:.$A2]))""", "#NAME?")]
    [InlineData("of:=OFFSET(([.A1]~[$Gone.$A1:.$A2]);0;0;-1;1)", "#NAME?")]
    [InlineData("of:=OFFSET(([.A1]~[$Gone.$A1:.$A2]);NA();0)", "#NAME?")]
    [InlineData("of:=ERROR.TYPE((OFFSET([$Absent.$A1:.$A2];0;0)))", "NA()")]
    [InlineData("of:=ERROR.TYPE(OFFSET(([.A1]~[$Absent.$A1]);1;0;1;1))", "NA()")]
    [InlineData("of:=IFNA(OFFSET([$Absent.$A1:.$A2];0;0);17)", "_xlfn.IFNA(ROW(IF(TRUE(),0)),17)")]
    [InlineData("of:=IFNA(OFFSET(([.A1]~[$Absent.$A1]);1;1;2;2);17)", "_xlfn.IFNA(ROW(IF(TRUE(),0)),17)")]
    [InlineData("of:=IFNA(OFFSET(([.A1]~[$Absent.$A1]);0;0;0;1);17)", "_xlfn.IFNA(INDEX(0,-1,1),17)")]
    [InlineData("of:=IFNA(OFFSET([$Absent.$A1:.$A2];0;0;1;-1);17)", "_xlfn.IFNA(INDEX(0,-1,1),17)")]
    [InlineData("of:=IFNA(OFFSET(([.A1]~[$Absent.$A1]);NA();0;0;1);17)", "_xlfn.IFNA(NA(),17)")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([$Absent.$A1:.$A2];0;0);17))", "NA()")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET(([.A1]~[$Absent.$A1]);0;0;1;0);17))", "NA()")]
    [InlineData("of:=ERROR.TYPE(IFERROR(OFFSET([$Absent.$A1:.$A2];0;0);17))", "ERROR.TYPE(IFERROR(ROW(IF(TRUE(),0)),17))")]
    [InlineData("of:=ERROR.TYPE(OFFSET([$Absent.$A1];0;0))", "ERROR.TYPE(INDEX(0,2,1))")]
    [InlineData("of:=OFFSET([$Absent.$A1];IF([.$D$2]>0;1;NA());0)",
        "_xlfn.LET(_xlpm.OdsOox.Offset.1,IF(IF(ISLOGICAL($D$2),N($D$2),$D$2)>0,1,NA()),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,INDEX(0,2,1)))")]
    [InlineData("of:=OFFSET(([.A1]~[$Absent.$A1]);IF([.$D$2]>0;1;NA());0)", "INDEX(0,2,1)")]
    [InlineData("of:=ERROR.TYPE((OFFSET([$Absent.$A1:.$A2];IF([.$D$2]>0;1;NA());IF([.$D$3]>0;1;1/0))))",
        "ERROR.TYPE(_xlfn.LET(_xlpm.OdsOox.Offset.1,IF(IF(ISLOGICAL($D$2),N($D$2),$D$2)>0,1,NA()),"
        + "_xlpm.OdsOox.Offset.2,IF(IF(ISLOGICAL($D$3),N($D$3),$D$3)>0,1,1/0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,IF(ISERROR(_xlpm.OdsOox.Offset.2),_xlpm.OdsOox.Offset.2,0))))")]
    [InlineData("of:=IFNA(OFFSET([$Absent.$A1:.$A2];IF([.$D$2]>0;1;NA());0;IF([.$D$4]>0;1;0);1);17)",
        "_xlfn.IFNA(_xlfn.LET(_xlpm.OdsOox.Offset.1,IF(IF(ISLOGICAL($D$2),N($D$2),$D$2)>0,1,NA()),"
        + "_xlpm.OdsOox.Offset.3,IF(IF(ISLOGICAL($D$4),N($D$4),$D$4)>0,1,0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,IF(ISERROR(_xlpm.OdsOox.Offset.3),_xlpm.OdsOox.Offset.3,"
        + "IF(_xlpm.OdsOox.Offset.3<1,INDEX(0,-1,1),ROW(IF(TRUE(),0)))))),17)")]
    [InlineData("of:=ISNA(OFFSET(([.A1]~[$Absent.$A1:.$A2]);0;0;IF([.$D$4]>0;1;0);1))",
        "ISNA(_xlfn.LET(_xlpm.OdsOox.Offset.3,IF(IF(ISLOGICAL($D$4),N($D$4),$D$4)>0,1,0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.3),_xlpm.OdsOox.Offset.3,IF(_xlpm.OdsOox.Offset.3<1,INDEX(0,-1,1),ROW(IF(TRUE(),0))))))")]
    [InlineData("of:=OFFSET([#REF!];0;0;IF([.$D$4]>0;1;0);1)",
        "_xlfn.LET(_xlpm.OdsOox.Offset.3,IF(IF(ISLOGICAL($D$4),N($D$4),$D$4)>0,1,0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.3),_xlpm.OdsOox.Offset.3,IF(_xlpm.OdsOox.Offset.3<1,INDEX(0,-1,1),ROW(IF(TRUE(),0)))))")]
    [InlineData("of:=OFFSET([#REF!];0;0;-1;1)", "INDEX(0,-1,1)")]
    [InlineData("of:=IFNA(OFFSET([#REF!];0;0;1;0);17)", "_xlfn.IFNA(INDEX(0,-1,1),17)")]
    [InlineData("of:=ERROR.TYPE(OFFSET([#REF!];0;0;0;1))", "NA()")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([#REF!];0;0;1;-1);17))", "NA()")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([#REF!];0;0);17))", "NA()")]
    [InlineData("of:=IFNA(OFFSET([#REF!];0;0;1;1);17)", "_xlfn.IFNA(ROW(IF(TRUE(),0)),17)")]
    [InlineData("of:=OFFSET([$Absent.$A1];[#REF!];IF([.$D$3]>0;1;1/0))",
        "_xlfn.LET(_xlpm.OdsOox.Offset.2,IF(IF(ISLOGICAL($D$3),N($D$3),$D$3)>0,1,1/0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.2),_xlpm.OdsOox.Offset.2,INDEX(0,2,1)))")]
    [InlineData("of:=OFFSET([#REF!];[#REF!];IF([.$D$3]>0;1;1/0))",
        "_xlfn.LET(_xlpm.OdsOox.Offset.2,IF(IF(ISLOGICAL($D$3),N($D$3),$D$3)>0,1,1/0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.2),_xlpm.OdsOox.Offset.2,INDEX(0,2,1)))")]
    [InlineData("of:=ERROR.TYPE(OFFSET([#REF!];[#REF!];IF([.$D$3]>0;1;1/0)))",
        "ERROR.TYPE(_xlfn.LET(_xlpm.OdsOox.Offset.1,INDEX(0,2,1),_xlpm.OdsOox.Offset.2,IF(IF(ISLOGICAL($D$3),N($D$3),$D$3)>0,1,1/0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,IF(ISERROR(_xlpm.OdsOox.Offset.2),_xlpm.OdsOox.Offset.2,0))))")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([$Absent.$A1:.$A2];IF([.D2]>0;1;NA());0);1/0))",
        "ERROR.TYPE(_xlfn.IFNA(_xlfn.LET(_xlpm.OdsOox.Offset.1,IF(IF(ISLOGICAL(D2),N(D2),D2)>0,1,NA()),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,0)),1/0))")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([$Absent.$A1];IF([.D2]>0;1;NA());0);#NUM!))",
        "ERROR.TYPE(_xlfn.IFNA(_xlfn.LET(_xlpm.OdsOox.Offset.1,IF(IF(ISLOGICAL(D2),N(D2),D2)>0,1,NA()),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,INDEX(0,2,1))),#NUM!))")]
    [InlineData("of:=IFNA(OFFSET([$Absent.$A1:.$A2];IF([.D2]>0;1;NA());0);1/0)",
        "_xlfn.IFNA(_xlfn.LET(_xlpm.OdsOox.Offset.1,IF(IF(ISLOGICAL(D2),N(D2),D2)>0,1,NA()),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,ROW(IF(TRUE(),0)))),1/0)")]
    [InlineData("of:=OFFSET([#REF!];NA();IF([.$D$3]>0;1;1/0))",
        "_xlfn.LET(_xlpm.OdsOox.Offset.1,NA(),_xlpm.OdsOox.Offset.2,IF(IF(ISLOGICAL($D$3),N($D$3),$D$3)>0,1,1/0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.1),_xlpm.OdsOox.Offset.1,IF(ISERROR(_xlpm.OdsOox.Offset.2),_xlpm.OdsOox.Offset.2,ROW(IF(TRUE(),0)))))")]
    [InlineData("of:=OFFSET([#REF!];#N/A;IF([.$D$3]>0;1;1/0))",
        "_xlfn.LET(_xlpm.OdsOox.Offset.2,IF(IF(ISLOGICAL($D$3),N($D$3),$D$3)>0,1,1/0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.2),_xlpm.OdsOox.Offset.2,#N/A))")]
    [InlineData("of:=OFFSET([#REF!];#REF!;#N/A;IF([.$D$4]>0;1;0);1)",
        "_xlfn.LET(_xlpm.OdsOox.Offset.3,IF(IF(ISLOGICAL($D$4),N($D$4),$D$4)>0,1,0),"
        + "IF(ISERROR(_xlpm.OdsOox.Offset.3),_xlpm.OdsOox.Offset.3,INDEX(0,2,1)))")]
    [InlineData("of:=INDEX(([.A1]~[$Gone.$A1:.$A2]);1;1;2)", "#NAME?")]
    [InlineData("of:=ISNA(INDEX(([.A1]~[$Gone.$A1:.$A2]);NA();1;1))", "ISNA(NA())")]
    [InlineData("of:=ERROR.TYPE(INDEX(([.A1]~[$Gone.$A1:.$A2]);1;1;0))", "NA()")]
    [InlineData("of:=SUM(NA()~[$Gone.$A1:.$A2])", "SUM(#N/A)")]
    [InlineData("of:=SUM([$Gone.$A1:.$A2]~NA())", "SUM(#NAME?)")]
    [InlineData("of:=IF(FALSE();[$Absent.$A1];SUM([.A1]~[.A2]))", "IF(FALSE(),INDEX(0,2,1),SUM((A1,A2)))")]
    [InlineData("of:=SUM([$Absent.$A1];[.A1]~[.A2])", "SUM(INDEX(0,2,1),(A1,A2))")]
    [InlineData("of:=IFERROR(([$Absent.$A$1]);7)", "INDEX(0,2,1)")]
    [InlineData("of:=IFERROR(SUM([$_OdsOoxOrdinals.$A$1]);7)", "IFERROR(SUM(INDEX(0,2,1)),7)")]
    [InlineData("of:=IFERROR(IF([.D2];[$Absent.$A$1];1);7)", "CHOOSE(IFERROR(IF(D2,2,3),1),7,INDEX(0,2,1),IFERROR(1,7))")]
    [InlineData("""of:=CELL("ROW";[$Absent.$A$1:.$A$2])""", "#NAME?")]
    [InlineData("of:=Tax_Rate+$$Tax_Rate+'Other'.$$'Tax_Rate'", "Tax_Rate+Tax_Rate+'Other'!Tax_Rate")]
    [MemberData(nameof(TextJoinAtNativeArity))]
    [MemberData(nameof(BranchesAtNativeArity))]
    public async Task TokensPreserveOperatorsReferencesStringsAndArgumentBoundaries(string source, string expected)
    {
        using var input = Input(Cell(source, "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Cells(zip).Single();
        Assert.Equal(expected, cell.Element(S + "f")?.Value);
        Assert.Equal("5", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("ERROR.TYPE(SQRT(-4))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE((SQRT([.D7])))+0", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE(LN(FALSE()))", "<=0,0,LN(")]
    [InlineData("ERROR.TYPE(LOG10(\"-4\"))", "<=0,0,LOG10(")]
    [InlineData("ERROR.TYPE(LOG(#NUM!))", "<=0,0,LN(")]
    [InlineData("ERROR.TYPE(LOG(2;1))", "=0),0,LN(")]
    [InlineData("ERROR.TYPE((LOG(-4;2)))+0", "=0),0,LN(")]
    [InlineData("ERROR.TYPE(LOG(8;))", "=0),0,LN(")]
    [InlineData("SQRT(-4)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(SQRT(-4)+1)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(IFNA(SQRT(-4);1/0))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE((IFNA((LOG(8;1));FALSE())))+0", "=0),0,LN(")]
    [InlineData("ERROR.TYPE(IFNA(LOG(#N/A;1/0);#NUM!))", ",_xlpm.math.nraw),#NUM!))")]
    [InlineData("ERROR.TYPE(IFNA(LOG([#REF!];NA());1/0))", ",_xlpm.math.nraw),1/0))")]
    [InlineData("IFNA(SQRT(-4);1/0)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(IFNA(SQRT(-4)+1;1/0))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(IFNA(SQRT(-4);1/0)+1)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(IFNA(SQRT(-4);[.D7]))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(IFNA(IFNA(SQRT(-4);NA());1/0))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(IFERROR(SQRT(-4);#NUM!))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE((IFERROR(NA();(SQRT([.D7])))))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE(IFNA([.D6];SQRT([.D7])))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE(IF([.D6]>0;7;LN([.D7])))", "<=0,0,LN(")]
    [InlineData("ERROR.TYPE(IFNA(NA();LOG(#N/A;1/0)))", "*1))),_xlpm.math.nraw)))")]
    [InlineData("ERROR.TYPE(IFNA(SQRT([.D7]);LN([.D7])))", "<=0,#VALUE!,LN(")]
    [InlineData("ERROR.TYPE(IFERROR(NA();SQRT([.D7]))+1)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(IFNA(NA();SQRT([.D7])+1))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(CHOOSE([.D6];SQRT([.D7]);1/0))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE((CHOOSE([.D6];7;LN([.D7]))))+0", "<=0,0,LN(")]
    [InlineData("ERROR.TYPE(CHOOSE(1;LOG(#NUM!;1/0);7))", "*1))),_xlpm.math.nraw),7))")]
    [InlineData("ERROR.TYPE(CHOOSE([.D6]+0;SQRT([.D7]);7))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(CHOOSE([.D6];SQRT([.D7])+1;7))", "<0,#VALUE!,SQRT(")]
    [InlineData("CHOOSE([.D6];SQRT([.D7]);7)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];1;SQRT([.D7]);2;7))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];1;SQRT([.D7]);2;7;17))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH(1;1;LOG(#NUM!;1/0);2;7))", "*1))),_xlpm.math.nraw),2,7))")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];1;7;SQRT([.D7])))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];1;SQRT([.D7]);\"2\";7))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];SQRT([.D7]);7;2;8))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6]+0;1;SQRT([.D7]);2;7))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];SQRT([.D7])))", "<0,0,SQRT(")]
    [InlineData("ERROR.TYPE((COM.MICROSOFT.IFS([.D6];7;TRUE();LOG10([.D7]))))", "<=0,0,LOG10(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];LOG(#NUM!;1/0);TRUE();1/0))", "_xlpm.math.nraw),TRUE(),1/0))")]
    [InlineData("COM.MICROSOFT.IFS([.D6];SQRT([.D7]);TRUE();7)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];SQRT([.D7]);TRUE();7)+1)", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6]+0;SQRT([.D7]);TRUE();7))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];SQRT([.D7])+0;TRUE();7))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];SQRT([.D7]);[.D7];7))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];SQRT([.D7]);TRUE();[.D7]+1))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6]=1;SQRT([.D7]);TRUE();7))", "<0,#VALUE!,SQRT(")]
    [InlineData("ERROR.TYPE(LOG(-4;2)+1)", "=0),#VALUE!,LN(")]
    [InlineData("ERROR.TYPE(IFERROR(LOG(-4;2);#NULL!))", "=0),#VALUE!,LN(")]
    [InlineData("LOG(#NUM!;1/0)", "IF(ISERROR(_xlpm.math.braw)*NOT(ISREF(_xlpm.math.braw))")]
    public async Task CompleteClassifierPreservesMathDomainProvenance(string source, string domainBranch)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains(domainBranch, Cells(zip).Single().Element(S + "f")!.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("", ",1/0))")]
    [InlineData(";17", ",1/0,17))")]
    public async Task ClassifiedMathSwitchUsesTypedKeysAndSingleResultArms(string defaultArgument, string ending)
    {
        var source = $"of:=ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];-0.5;SQRT([.D7]);2;1/0{defaultArgument}))";
        using var input = Input(Cell(source, "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.StartsWith("""ERROR.TYPE(_xlfn.SWITCH(IF(ISBLANK(D6),"",IF(ISLOGICAL(D6),--D6,D6)),IF(ISTEXT(D6),(-0.5)&"",-0.5),""",
            formula, StringComparison.Ordinal);
        Assert.Contains(""",IF(ISTEXT(D6),(2)&"",2),""", formula, StringComparison.Ordinal);
        Assert.Equal(2, formula.Split("SQRT(", StringSplitOptions.None).Length);
        Assert.EndsWith(ending, formula, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("", "", false)]
    [InlineData(";FALSE()", ",FALSE()", false)]
    [InlineData("", "", true)]
    public async Task OrdinaryNumericSwitchKeepsTypedKeysAndSingleOrderedResultArms(string defaultArgument, string ending, bool grouped)
    {
        var source = $"COM.MICROSOFT.SWITCH([.D6];0;21;-0.5;\"selected\";-0.5;1/0;2;TRUE(){defaultArgument})";
        const string prefix = """_xlfn.SWITCH(IF(ISBLANK(D6),"",IF(ISLOGICAL(D6),--D6,D6)),IF(ISTEXT(D6),(0)&"",0),21,IF(ISTEXT(D6),(-0.5)&"",-0.5),"selected",IF(ISTEXT(D6),(-0.5)&"",-0.5),1/0,IF(ISTEXT(D6),(2)&"",2),TRUE()""";
        var expected = prefix + ending + ")";
        using var input = Input(Cell("of:=" + Group(source), "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Group(expected), Cells(zip).Single().Element(S + "f")!.Value);
        await Validate(output);

        string Group(string formula) => grouped ? "((" + formula + "))" : formula;
    }

    [Theory]
    [InlineData("COM.MICROSOFT.SWITCH([.D6]+0;0;23;2;7)", "_xlfn.SWITCH(D6+0,0,")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH(1;0;SQRT([.D7]);2;7))", "ERROR.TYPE(_xlfn.SWITCH(1,0,")]
    [InlineData("""ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];"1";SQRT([.D7]);2;7))""",
        """ERROR.TYPE(_xlfn.SWITCH(D6,"1",""")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.SWITCH([.D6];0;17;2;7;SQRT([.D7])))",
        "ERROR.TYPE(_xlfn.SWITCH(D6,0,17,2,7,")]
    public async Task UnqualifiedSwitchSelectorsAndKeysKeepNativeTranslation(string source, string prefix)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.StartsWith(prefix, formula, StringComparison.Ordinal);
        Assert.DoesNotContain("IF(ISTEXT(D6)", formula, StringComparison.Ordinal);
        await Validate(output);
    }

    [Fact]
    public async Task AuthoredSwitchArrayKeepsNativeSelectorsAndKeys()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Entry"><table:table-column/><table:table-row>
            <table:table-cell table:formula="of:=COM.MICROSOFT.SWITCH([.$C$1];0;10;1;20;99)"
                table:number-matrix-columns-spanned="1" table:number-matrix-rows-spanned="1" office:value-type="float" office:value="10"/>
            </table:table-row></table:table>
            """);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!;
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Equal("_xlfn.SWITCH($C$1,0,10,1,20,99)", formula.Value);
        await Validate(output);
    }

    [Fact]
    public async Task ClassifiedSwitchWithNamedSelectorKeepsNativeTranslation()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions><table:named-expression table:name="Selector" table:expression="of:=2"/></table:named-expressions>
            <table:table table:name="Entry"><table:table-row>
            <table:table-cell table:formula="of:=ERROR.TYPE(COM.MICROSOFT.SWITCH(Selector;0;SQRT([.D7]);2;7))" office:value-type="float" office:value="5"/>
            </table:table-row></table:table>
            """);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.StartsWith("ERROR.TYPE(_xlfn.SWITCH(Selector,0,", Cells(zip).Single().Element(S + "f")!.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwitchKeepsNativeKeysWhenTypedKeysWouldExceedFormulaLength(bool classify)
    {
        const string sheet = "Thirty character worksheet id";
        var otherKeys = string.Join(';', Enumerable.Range(1, 125)
            .Select(key => FormattableString.Invariant($"{123456789012345L + key};7")));
        var source = $"COM.MICROSOFT.SWITCH([$'{sheet}'.$D$6];0;SQRT([.D7]);{otherKeys})";
        source = classify ? $"ERROR.TYPE({source})" : source;
        using var input = Input(Cell("of:=" + source, "float", "5"), "", "Entry", sheet);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        var prefix = classify ? "ERROR.TYPE(" : "";
        Assert.StartsWith($"{prefix}_xlfn.SWITCH('{sheet}'!$D$6,0,", formula, StringComparison.Ordinal);
        Assert.Contains(classify ? "<0,0,SQRT(" : "<0,#VALUE!,SQRT(", formula, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData(false, 1131, 8160)]
    [InlineData(true, 415, 8159)]
    public async Task ComposedSwitchKeepsNativeKeysWhenOtherCallsExpand(bool mappedOuter, int paddingTerms, int expectedLength)
    {
        var source = "COM.MICROSOFT.SWITCH([.D6];0;7;1;8;9)"
            + string.Concat(Enumerable.Repeat("+SQRT([.D7])", 16))
            + string.Concat(Enumerable.Repeat("+1", paddingTerms));
        if (mappedOuter) { source = $"POWER({source};2)"; }
        using var input = Input(Cell("of:=" + source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.Equal(expectedLength, formula.Length);
        Assert.Contains("_xlfn.SWITCH(D6,0,7,1,8,9)", formula, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("ABS(", ")")]
    [InlineData("10+", "*2")]
    [InlineData("", "&\"_xlfn.SWITCH(D6,0,7,1,8,9)\"")]
    public async Task ComposedSwitchUsesTypedKeysAtTheSurvivingToken(string prefix, string suffix)
    {
        const string authored = "COM.MICROSOFT.SWITCH([.D6];0;7;1;8;9)";
        const string typed = """_xlfn.SWITCH(IF(ISBLANK(D6),"",IF(ISLOGICAL(D6),--D6,D6)),IF(ISTEXT(D6),(0)&"",0),7,IF(ISTEXT(D6),(1)&"",1),8,9)""";
        using var input = Input(Cell("of:=" + prefix + authored + suffix, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(prefix + typed + suffix, Cells(zip).Single().Element(S + "f")!.Value);
        await Validate(output);
    }

    [Fact]
    public async Task ComposedSwitchMeasuresTheTranslatedSuffixBeforeEmittingTypedKeys()
    {
        var source = "of:=COM.MICROSOFT.SWITCH([.D6];0;7;1;8;9)"
            + string.Concat(Enumerable.Repeat("+SQRT([.D7])", 16))
            + string.Concat(Enumerable.Repeat("+1", 1060));
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.StartsWith("_xlfn.SWITCH(IF(ISBLANK(D6)", formula, StringComparison.Ordinal);
        Assert.InRange(formula.Length, 8000, 8192);
        Assert.Equal(17, formula.Split("SQRT(", StringSplitOptions.None).Length);
        await Validate(output);
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task ComposedSwitchChecksTheCompleteFormulaNesting(int outerCalls, bool typed)
    {
        var source = "of:=" + string.Concat(Enumerable.Repeat("ABS(", outerCalls))
            + "COM.MICROSOFT.SWITCH([.D6];0;7;1;8;9)" + new string(')', outerCalls);
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.Contains(typed ? "_xlfn.SWITCH(IF(ISBLANK(D6)" : "_xlfn.SWITCH(D6,0,7,1,8,9)",
            formula, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.SWITCH([.D6];0;7;1;8;9)^2")]
    [InlineData("COM.MICROSOFT.SWITCH([.D6];0;7;1;8;9)+COM.MICROSOFT.SWITCH([.D7];0;7;1;8;9)")]
    public async Task LostOrMultipleComposedSwitchSitesKeepNativeKeys(string source)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.Contains("_xlfn.SWITCH(D6,0,7,1,8,9)", formula, StringComparison.Ordinal);
        Assert.DoesNotContain("ISBLANK(D6)", formula, StringComparison.Ordinal);
        Assert.DoesNotContain("ISBLANK(D7)", formula, StringComparison.Ordinal);
        await Validate(output);
    }

    private const string AuthoredNumericSwitch = "COM.MICROSOFT.SWITCH([.D6];0;7;1;8;9)";
    private const string NativeNumericSwitch = "_xlfn.SWITCH(D6,0,7,1,8,9)";
    private const string TypedNumericSwitch = """_xlfn.SWITCH(IF(ISBLANK(D6),"",IF(ISLOGICAL(D6),--D6,D6)),IF(ISTEXT(D6),(0)&"",0),7,IF(ISTEXT(D6),(1)&"",1),8,9)""";

    [Theory]
    [InlineData("TRUE()", true)]
    [InlineData("[.D7]=1", false)]
    public async Task MappedIfKeepsTypedSwitchInItsNativeResultArm(string condition, bool firstArm)
    {
        var source = firstArm
            ? $"IF({condition};({AuthoredNumericSwitch});\"{NativeNumericSwitch}\")"
            : $"IF({condition};17;({AuthoredNumericSwitch}))";
        // POWER syntax causes IF to enter the mapped path without requiring an
        // arithmetic scope for this independent literal POWER call.
        var formula = await ReadSwitchFormula(source + "+POWER(2;3)");
        Assert.StartsWith("IF(", formula, StringComparison.Ordinal);
        Assert.EndsWith(firstArm ? $",({TypedNumericSwitch}),\"{NativeNumericSwitch}\")+POWER(2,3)"
            : $",17,({TypedNumericSwitch}))+POWER(2,3)", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(8192)]
    [InlineData(8193)]
    public async Task MappedIfChecksTheFullTypedSwitchLength(int typedLength)
    {
        var padding = typedLength - $"IF(TRUE(),{TypedNumericSwitch},17)+POWER(2,3)".Length;
        var tail = string.Concat(Enumerable.Repeat("+1", padding / 2 - padding % 2)) + (padding % 2 == 0 ? "" : "+10");
        var formula = await ReadSwitchFormula($"IF(TRUE();{AuthoredNumericSwitch};17)+POWER(2;3){tail}");
        var expected = typedLength == 8192 ? TypedNumericSwitch : NativeNumericSwitch;
        Assert.Equal($"IF(TRUE(),{expected},17)+POWER(2,3){tail}", formula);
    }

    [Theory]
    [InlineData(59, true)]
    [InlineData(60, false)]
    public async Task MappedIfChecksTheFullTypedSwitchNesting(int outerCalls, bool typed)
    {
        var prefix = string.Concat(Enumerable.Repeat("NOT(", outerCalls));
        var suffix = new string(')', outerCalls);
        var formula = await ReadSwitchFormula($"{prefix}IF(TRUE();{AuthoredNumericSwitch};0){suffix}+POWER(2;3)");
        Assert.Equal($"{prefix}IF(TRUE(),{(typed ? TypedNumericSwitch : NativeNumericSwitch)},0){suffix}+POWER(2,3)", formula);
    }

    [Theory]
    [InlineData("IF(TRUE();{0};{0})+POWER(2;3)")]
    [InlineData("IF(TRUE();{0};0)+IF(TRUE();{0};0)+POWER(2;3)")]
    [InlineData("IF([.D7]=1;{0};POWER([.D8];2))")]
    [InlineData("IF(([.D7]=1)+([.D8]=2);{0};0)+POWER(2;3)")]
    [InlineData("IF(TRUE();{0})+POWER(2;3)")]
    [InlineData("IF({0};11;17)+POWER(2;3)")]
    public async Task MappedIfKeepsUnqualifiedSwitchSitesNative(string template)
    {
        var formula = await ReadSwitchFormula(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, AuthoredNumericSwitch));
        Assert.Contains(NativeNumericSwitch, formula, StringComparison.Ordinal);
        Assert.DoesNotContain("ISBLANK(D6)", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(";0")]
    public async Task MappedIfSiteKeepsAnIndependentComposedSwitch(string falseArm)
    {
        var formula = await ReadSwitchFormula($"{AuthoredNumericSwitch}+IF(TRUE();{AuthoredNumericSwitch}{falseArm})+POWER(2;3)");
        Assert.Equal($"{TypedNumericSwitch}+IF(TRUE(),{NativeNumericSwitch}{falseArm.Replace(';', ',')})+POWER(2,3)", formula);
    }

    [Fact]
    public async Task MappedIfKeepsArrayAndNamedSwitchSitesNative()
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:named-expressions><table:named-expression table:name="SwitchResult"
              table:expression="of:=IF(TRUE();COM.MICROSOFT.SWITCH([$Entry.$D$6];0;7;1;8;9);17)+POWER(2;3)"/></table:named-expressions>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:formula="of:=IF(TRUE();{{AuthoredNumericSwitch}};17)+POWER(2;3)" office:value-type="float" office:value="15"
                table:number-matrix-columns-spanned="1" table:number-matrix-rows-spanned="1"/>
            </table:table-row></table:table>
            """);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var expression = Cells(zip).Single().Element(S + "f")!;
        Assert.Equal("array", (string?)expression.Attribute("t"));
        Assert.Contains(NativeNumericSwitch, expression.Value, StringComparison.Ordinal);
        var definedName = Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single();
        Assert.Contains("_xlfn.SWITCH('Entry'!$D$6,0,7,1,8,9)", definedName.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("POWER(({0});2)", "braw")]
    [InlineData("POWER(-8;{0})", "eraw")]
    [InlineData("POWER({0};\"_xlfn.SWITCH(D6,0,7,1,8,9)\")", "braw")]
    public async Task PowerKeepsTypedSwitchInItsOriginalRawBinding(string template, string binding)
    {
        var formula = await ReadSwitchFormula(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, AuthoredNumericSwitch));
        Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
        Assert.Contains($"_xlpm.pw0.{binding},{TypedNumericSwitch},", formula, StringComparison.Ordinal);
        Assert.Equal(2, formula.Split(TypedNumericSwitch, StringSplitOptions.None).Length);
        if (template.Contains('"')) { Assert.Contains($"_xlpm.pw0.eraw,\"{NativeNumericSwitch}\",", formula, StringComparison.Ordinal); }
    }

    [Fact]
    public async Task PowerKeepsSwitchErrorsInTheirExistingOperandOrder()
    {
        const string authored = "COM.MICROSOFT.SWITCH([.D6];0;7;1;NA();2;#DIV/0!;9)";
        var formula = await ReadSwitchFormula($"POWER(#N/A;{authored})");
        Assert.Contains("_xlpm.pw0.braw,#N/A,", formula, StringComparison.Ordinal);
        Assert.Contains("_xlpm.pw0.eraw,_xlfn.SWITCH(IF(ISBLANK(D6)", formula, StringComparison.Ordinal);
        Assert.Contains("NA(),IF(ISTEXT(D6),(2)&\"\",2),#DIV/0!,9)", formula, StringComparison.Ordinal);
        Assert.Contains("IF(ISERROR(_xlpm.pw0.eraw)*NOT(ISREF(_xlpm.pw0.eraw)),_xlpm.pw0.eraw,_xlpm.pw0.braw)", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PowerChecksTheFullTypedSwitchLength()
    {
        var source = $"POWER({AuthoredNumericSwitch};2)";
        var core = WithoutPowerLocaleBranch(await ReadSwitchFormula(source), "b");
        Assert.Contains(TypedNumericSwitch, core, StringComparison.Ordinal);
        foreach (var limit in new[] { 8192, 8193 })
        {
            var padding = limit - core.Length;
            var tail = string.Concat(Enumerable.Repeat("+1", padding / 2 - padding % 2)) + (padding % 2 == 0 ? "" : "+10");
            var formula = await ReadSwitchFormula(source + tail);
            var expected = limit == 8192 ? core : core.Replace(TypedNumericSwitch, NativeNumericSwitch, StringComparison.Ordinal);
            Assert.Equal(expected + tail, formula);
        }
    }

    [Theory]
    [InlineData("POWER([.D6];2)", "b")]
    [InlineData("POWER(2;[.D6])", "e")]
    [InlineData("[.D6]^2", "b")]
    [InlineData("2^[.D6]", "e")]
    public async Task ScalarPowerAndCaretKeepTheOriginalExcelTextCoercion(string source, string operand)
    {
        var formula = await ReadSwitchFormula(source);
        var (original, branch) = PowerCoercionArms(operand);
        Assert.Contains(branch, formula, StringComparison.Ordinal);
        Assert.Equal(2, formula.Split(original, StringSplitOptions.None).Length);
    }

    [Fact]
    public async Task ScalarPowerTextCoercionUsesTheCompletedLengthBeforeEmission()
    {
        const string source = "POWER(2;[.D6])";
        var core = await ReadSwitchFormula(source);
        var original = WithoutPowerLocaleBranch(core, "e");
        foreach (var targetLength in new[] { 8192, 8193 })
        {
            var padding = targetLength - core.Length;
            var tail = string.Concat(Enumerable.Repeat("+1", padding / 2 - padding % 2)) + (padding % 2 == 0 ? "" : "+10");
            Assert.Equal((targetLength == 8192 ? core : original) + tail, await ReadSwitchFormula(source + tail));
        }
    }

    [Theory]
    [InlineData("POWER([.D6];2)+POWER([.D7];2)")]
    [InlineData("POWER(POWER([.D6];2);2)")]
    public async Task ScalarPowerTextCoercionKeepsMultipleRenderingsNative(string source)
    {
        var formula = await ReadSwitchFormula(source);
        var (original, branch) = PowerCoercionArms("b");
        Assert.Contains(original, formula, StringComparison.Ordinal);
        Assert.DoesNotContain(branch, formula, StringComparison.Ordinal);
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("POWER(2;[.D6])&\"|\"&(3^[.D7])", "e")]
    [InlineData("([.D6]^2)&\"|\"&POWER(5;[.D7])", "b")]
    public async Task EagerConcatenationSharesTwoPowerScopesInAuthoredOrder(string source, string firstOperand)
    {
        var formula = await ReadSwitchFormula(source);
        Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
        Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        var first = formula.IndexOf($"IF(IF(ISTEXT(_xlpm.pw0.{firstOperand}raw)", StringComparison.Ordinal);
        var second = formula.IndexOf("IF(IF(ISTEXT(_xlpm.pw1.eraw)", StringComparison.Ordinal);
        Assert.True(first >= 0 && second > first);
        Assert.Contains("&\"|\"&", formula, StringComparison.Ordinal);
    }

    private const string NestedPowerConcatenation = "POWER(POWER(2;[.D6]);2)&\"|\"&POWER(3;[.D7])";

    [Theory]
    [InlineData("POWER(POWER(2;[.D6])+0;2)&\"|\"&POWER(3;[.D7])")]
    [InlineData("POWER(2;POWER(2;[.D6]))&\"|\"&POWER(3;[.D7])")]
    [InlineData("POWER(POWER(POWER(2;[.D6]);2);2)&\"|\"&POWER(3;[.D7])")]
    [InlineData("POWER(POWER(2;[.D6]);2^2)&\"|\"&POWER(3;[.D7])")]
    public async Task UnqualifiedPowerConcatenationKeepsTheExistingFormula(string source)
    {
        var formula = await ReadSwitchFormula(source);
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("POWER(2;[.D6])&\"|\"&(3^[.D7])&\"|\"&POWER(5;[.D8])", 3)]
    [InlineData("(7^[.D9])&\"|\"&POWER(5;[.D8])&\"|\"&(3^[.D7])&\"|\"&POWER(2;[.D6])", 4)]
    [InlineData("POWER([.D6];[.D7])&\"|\"&([.D8]^[.D9])&\"|\"&POWER([.E6];[.E7])", 6)]
    public async Task EagerConcatenationSharesAdditionalRetainedPowerScopes(string source, int coercions)
    {
        var formula = await ReadSwitchFormula(source);
        Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
        Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        Assert.Equal(coercions + 1, formula.Split("IF(IF(ISTEXT(_xlpm.pw", StringSplitOptions.None).Length);
    }

    private const string PowerChoice = "CHOOSE([.A1];POWER(2;[.D6]);(3^[.D7]);POWER(5;[.D8]))";

    [Fact]
    public async Task LazyPowerChoiceSelectsOneRawExponentBeforeCoercion()
    {
        var formula = await ReadSwitchFormula(PowerChoice);
        Assert.StartsWith("_xlfn.LET(_xlpm.chindex,CHOOSE(A1,1,2,3),_xlpm.pw0.bval,CHOOSE(_xlpm.chindex,2,3,5),"
            + "_xlpm.pw0.eraw,CHOOSE(_xlpm.chindex,D6,D7,D8),", formula, StringComparison.Ordinal);
        Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        Assert.Contains("IF(IF(ISTEXT(_xlpm.pw0.eraw)", formula, StringComparison.Ordinal);
        Assert.Contains("IF(ISERROR(_xlpm.chindex),_xlpm.chindex,IF(ISERROR(_xlpm.pw0.bval)+ISERROR(_xlpm.pw0.eval),",
            formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(19)]
    [InlineData(30)]
    public async Task LazyPowerChoiceSharesOneProgramAcrossAllArms(int count)
    {
        var choices = Enumerable.Range(1, count).ToArray();
        var source = "CHOOSE([.A1];" + string.Join(';', choices.Select(i => $"POWER({i};[.D{i}])")) + ")";
        var formula = await ReadSwitchFormula(source);
        Assert.StartsWith($"_xlfn.LET(_xlpm.chindex,CHOOSE(A1,{string.Join(',', choices)}),"
            + $"_xlpm.pw0.bval,CHOOSE(_xlpm.chindex,{string.Join(',', choices)}),"
            + $"_xlpm.pw0.eraw,CHOOSE(_xlpm.chindex,{string.Join(',', choices.Select(i => $"D{i}"))}),", formula, StringComparison.Ordinal);
        Assert.Single(formula.Split("_xlfn.LET(", StringSplitOptions.None).Skip(1));
        Assert.Single(formula.Split("IF(IF(ISTEXT(_xlpm.pw0.eraw)", StringSplitOptions.None).Skip(1));
    }

    [Theory]
    [InlineData("CHOOSE([.A1]+0;POWER(2;[.D6]);3^[.D7];POWER(5;[.D8]))")]
    [InlineData("CHOOSE([.A1];POWER(-2;[.D6]);3^[.D7];POWER(5;[.D8]))")]
    [InlineData("CHOOSE([.A1];POWER([.D6];2);3^[.D7];POWER(5;[.D8]))")]
    [InlineData("CHOOSE([.A1];POWER(2;[.D6]);3^[.D7];;POWER(5;[.D8]))")]
    [InlineData("CHOOSE([.A1];POWER(2;[.D6])+0;3^[.D7];POWER(5;[.D8]))")]
    [InlineData(PowerChoice + "+1")]
    public async Task LazyPowerChoiceRequiresAnUnwrappedSelectorAndCompleteScalarArms(string source)
    {
        var formula = await ReadSwitchFormula(source);
        Assert.StartsWith("CHOOSE(", formula, StringComparison.Ordinal);
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(31, "", "")]
    [InlineData(30, "+1", "")]
    [InlineData(29, "", ";2")]
    [InlineData(29, "", ";UNKNOWN_FUNCTION(2)")]
    public async Task OverlengthPowerChoiceRequiresACompleteSupportedFormula(int count, string suffix, string extraArm)
    {
        var source = "CHOOSE([.A1];" + string.Join(';', Enumerable.Repeat("1^[.B1]", count)) + extraArm + ")" + suffix;
        var error = await Assert.ThrowsAsync<ConversionException>(() => ReadSwitchFormula(source));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Contains("8192-character bound", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LazyPowerChoiceChecksTheLengthOfTheSharedFormula()
    {
        var choices = Enumerable.Repeat("1", 30).ToArray();
        var compact = await ReadSwitchFormula(Source());
        var remaining = 8192 - compact.Length;
        for (var index = 0; index < choices.Length; index++)
        {
            choices[index] += "." + new string('0', remaining / choices.Length - 1 + (index < remaining % choices.Length ? 1 : 0));
        }
        Assert.Equal(8192, (await ReadSwitchFormula(Source())).Length);
        choices[0] += "0";
        var error = await Assert.ThrowsAsync<ConversionException>(() => ReadSwitchFormula(Source()));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);

        string Source() => "CHOOSE([.A1];" + string.Join(';', choices.Select(choice => $"{choice}^[.B1]")) + ")";
    }

    [Theory]
    [InlineData(NestedPowerConcatenation, 3)]
    [InlineData(NestedPowerConcatenation + "&\"|\"&POWER(5;[.D8])", 4)]
    public async Task EagerPowerConcatenationRetainsOneDirectChildAndItsLiveBinding(string source, int coercions)
    {
        var formula = await ReadSwitchFormula(source);
        Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
        Assert.Single(formula.Split("_xlfn.LET(", StringSplitOptions.None).Skip(1));
        Assert.Single(formula.Split("_xlpm.pw1.eraw,D6,", StringSplitOptions.None).Skip(1));
        Assert.Single(formula.Split("_xlpm.pw2.eraw,D7,", StringSplitOptions.None).Skip(1));
        Assert.Equal(coercions + 1, formula.Split("IF(IF(ISTEXT(_xlpm.pw", StringSplitOptions.None).Length);
    }

    [Fact]
    public async Task EagerPowerConcatenationChecksTheLengthWithRetainedChildBindings()
    {
        var shared = await ReadSwitchFormula(NestedPowerConcatenation);
        var suffix = "&\"" + new string('x', 8192 - shared.Length - 3) + "\"";
        Assert.Equal(shared[..^1] + suffix + ")", await ReadSwitchFormula(NestedPowerConcatenation + suffix));
        var fallback = await ReadSwitchFormula(NestedPowerConcatenation + suffix.Insert(suffix.Length - 1, "x"));
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", fallback, StringComparison.Ordinal);
        Assert.Equal(3, fallback.Split("_xlfn.LET(", StringSplitOptions.None).Length);
    }

    [Fact]
    public async Task AdditionalPowerConcatenationRequiresEveryCarrierToSurvive()
    {
        var formula = await ReadSwitchFormula(NestedPowerConcatenation + "&\"|\"&POWER(POWER(5;[.D8]);2)");
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ComposedPowerChoiceKeepsTheNativeFormulaAtTheLengthBound()
    {
        var native = await ReadSwitchFormula(PowerChoice + "&\"\"");
        var text = new string('x', 8192 - native.Length);
        Assert.Equal(native.Insert(native.Length - 1, text), await ReadSwitchFormula(PowerChoice + "&\"" + text + "\""));
        Assert.StartsWith("CHOOSE(", native, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdditionalPowerConcatenationKeepsTypedSwitchPriority()
    {
        var formula = await ReadSwitchFormula($"POWER({AuthoredNumericSwitch};2)&\"|\"&POWER(3;[.D7])&\"|\"&POWER(5;[.D8])");
        Assert.Contains(TypedNumericSwitch, formula, StringComparison.Ordinal);
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdditionalPowerConcatenationChecksTheCompletedFormulaLength()
    {
        var calls = Enumerable.Range(1, 10).Select(index => $"POWER(2;[.$D${index}])").ToArray();
        var source = string.Join("&\"|\"&", calls.Take(9));
        var merged = await ReadSwitchFormula(source);
        Assert.Equal(10, merged.Split("IF(IF(ISTEXT(_xlpm.pw", StringSplitOptions.None).Length);
        var literal = "&\"" + new string('x', 8192 - merged.Length - 3) + "\"";
        Assert.Equal(merged[..^1] + literal + ")", await ReadSwitchFormula(source + literal));
        var tooLong = await ReadSwitchFormula(source + literal.Insert(literal.Length - 1, "x"));
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", tooLong, StringComparison.Ordinal);
        Assert.Equal(10, tooLong.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        var tenCalls = await ReadSwitchFormula(string.Join("&\"|\"&", calls));
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", tenCalls, StringComparison.Ordinal);
        Assert.Equal(11, tenCalls.Split("_xlfn.LET(", StringSplitOptions.None).Length);
    }

    [Fact]
    public async Task PowerConcatenationKeepsAnExistingTypedSwitchProjection()
    {
        var formula = await ReadSwitchFormula($"POWER({AuthoredNumericSwitch};2)&\"|\"&POWER(3;[.D7])");
        Assert.Contains(TypedNumericSwitch, formula, StringComparison.Ordinal);
        Assert.Equal(3, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PowerConcatenationChecksTheFinalSharedFormulaLength()
    {
        const string source = "POWER(2;[.D6])&\"|\"&(3^[.D7])";
        var merged = await ReadSwitchFormula(source);
        Assert.Equal(2, merged.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        foreach (var targetLength in new[] { 8192, 8193 })
        {
            var remaining = targetLength - merged.Length;
            var chunks = new List<string>();
            while (remaining > 246)
            {
                var width = remaining is 247 or 248 ? 243 : 246;
                chunks.Add("&\"" + new string('x', width - 3) + "\"");
                remaining -= width;
            }
            chunks.Add("&\"" + new string('x', remaining - 3) + "\"");
            var tail = string.Concat(chunks);
            var formula = await ReadSwitchFormula(source + tail);
            if (targetLength == 8192) { Assert.Equal(merged[..^1] + tail + ")", formula); }
            else
            {
                Assert.DoesNotContain("IF(IF(ISTEXT(_xlpm.pw", formula, StringComparison.Ordinal);
                Assert.Equal(3, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
                Assert.EndsWith(tail, formula, StringComparison.Ordinal);
            }
        }
    }

    private static string WithoutPowerLocaleBranch(string formula, string operand)
    {
        var (original, branch) = PowerCoercionArms(operand);
        Assert.Contains(branch, formula, StringComparison.Ordinal);
        return formula.Replace(branch, original, StringComparison.Ordinal);
    }

    private static (string Original, string Branch) PowerCoercionArms(string operand)
    {
        var raw = "_xlpm.pw0." + operand + "raw";
        var parsed = "_xlpm.pw0." + operand + "txt";
        const string guard = "IFERROR(_xlfn.ORG.LIBREOFFICE.REGEX(\"0\",\"0\",\"x\")=\"x\",FALSE())";
        var original = $"IF({parsed}=\"TRUE\",1,IF({parsed}=\"FALSE\",0,{parsed}*1))";
        return (original, $"IF(IF(ISTEXT({raw}),{guard},FALSE()),{raw}*1,{original})");
    }

    [Fact]
    public async Task PowerRetainsTheExistingFullNestingLimitWithSwitch()
    {
        var power = $"POWER({AuthoredNumericSwitch};2)";
        // The deepest translated POWER path includes 11 functions.
        var atLimit = string.Concat(Enumerable.Repeat("NOT(", 53)) + power + new string(')', 53);
        Assert.Contains(TypedNumericSwitch, await ReadSwitchFormula(atLimit), StringComparison.Ordinal);
        using var input = Input(Cell("of:=NOT(" + atLimit + ")", "float", "0"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, failure.Failure);
        Assert.Contains("64-function nesting bound", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("POWER({0};{0})")]
    [InlineData("POWER({0};2)+POWER({0};2)")]
    [InlineData("POWER({0}+1;2)")]
    [InlineData("POWER(-{0};2)")]
    [InlineData("POWER({0};)")]
    [InlineData("POWER({0};2)^2")]
    public async Task PowerKeepsDuplicateOrRewrittenSwitchSitesNative(string template)
    {
        var formula = await ReadSwitchFormula(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, AuthoredNumericSwitch));
        Assert.Contains(NativeNumericSwitch, formula, StringComparison.Ordinal);
        Assert.DoesNotContain("ISBLANK(D6)", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{0}+POWER({0};2)", false)]
    [InlineData("IF(TRUE();{0};17)+POWER({0};2)", true)]
    [InlineData("POWER({0};2)+IF(TRUE();{0};17)", true)]
    public async Task PowerPreservesTheExistingSwitchSelectionPriority(string template, bool inIf)
    {
        var formula = await ReadSwitchFormula(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, AuthoredNumericSwitch));
        var selected = inIf ? $"IF(TRUE(),{TypedNumericSwitch},17)" : TypedNumericSwitch + "+";
        Assert.Contains(selected, formula, StringComparison.Ordinal);
        Assert.Contains($".braw,{NativeNumericSwitch},", formula, StringComparison.Ordinal);
        Assert.Equal(2, formula.Split(TypedNumericSwitch, StringSplitOptions.None).Length);
    }

    private static async Task<string> ReadSwitchFormula(string source)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        await Validate(output);
        return formula;
    }

    [Theory]
    [InlineData("COM.MICROSOFT.IFS([.D6]=1;37;[.D6]=2;11;TRUE();19)", "IFS")]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6]=1;1/0;[.D6]=2;#NUM!;TRUE();NA()))", "IFS")]
    [InlineData("COM.MICROSOFT.IFS([.D6]=1;TRUE();[.D7]=2;11;TRUE();FALSE())", "CHOOSE")]
    [InlineData("COM.MICROSOFT.IFS([.D6]=1;TRUE();[.D7]=2;#N/A;TRUE();\"fallback\")", "CHOOSE")]
    [InlineData("COM.MICROSOFT.IFS([.D6]=1;[.D7];[.D6]=2;11;TRUE();FALSE())", "")]
    [InlineData("COM.MICROSOFT.IFS([.D6]=1;37;[.D6]=2;11)", "")]
    public async Task IfsSharesGeneratedEqualitiesOnlyForQualifiedResults(string source, string selector)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.Equal(selector.Length == 0 ? 3 : 2, formula.Split("_xlfn.LET(").Length);
        if (selector.Length != 0)
        {
            Assert.Contains(",IFERROR(NOT(_xlpm.ifs.", formula, StringComparison.Ordinal);
            Assert.Contains(selector == "IFS" ? ",_xlfn.IFS(_xlpm.ifs." : "CHOOSE(_xlfn.LET(", formula,
                StringComparison.Ordinal);
        }
        await Validate(output);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.IFS([.D6];19)", 1)]
    [InlineData("COM.MICROSOFT.IFS([.D6];TRUE();TRUE();\"fallback\")", 1)]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];1/0;TRUE();NA()))", 1)]
    [InlineData("COM.MICROSOFT.IFS([.D6];\"first\";[.D7];FALSE();TRUE();79)", 2)]
    [InlineData("COM.MICROSOFT.IFS([.D6];19;[.D7];7)", 0)]
    [InlineData("COM.MICROSOFT.IFS([.D6]+0;19;TRUE();7)", 0)]
    [InlineData("COM.MICROSOFT.IFS([.D6];[.D7];TRUE();7)", 0)]
    [InlineData("COM.MICROSOFT.IFS([.D6]=1;19;[.D7]=2;7;TRUE();11)", 0)]
    [InlineData("ERROR.TYPE(COM.MICROSOFT.IFS([.D6];SQRT([.D7]);TRUE();7))", 0)]
    [InlineData("IF([.D6];TRUE();\"fallback\")", 0)]
    public async Task IfsCoercesOnlyQualifiedDirectCellPredicates(string source, int coercions)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.Equal(coercions + 1, formula.Split("=\"\",#VALUE!,IF(TRIM(").Length);
        if (coercions != 0)
        {
            Assert.Contains("_xlfn.IFS(IF(ISTEXT(D6),IF(TRIM(D6)=\"\",#VALUE!", formula, StringComparison.Ordinal);
            Assert.Contains("IF(TRIM(D6)=\"TRUE\",1,IF(TRIM(D6)=\"FALSE\",0,TRIM(D6)*1))),D6)", formula, StringComparison.Ordinal);
        }
        await Validate(output);
    }

    [Fact]
    public async Task MathClassifierKeepsThePrimaryErrorSoTheHandlerSelectsItsFallback()
    {
        using var input = Input(Cell("of:=ERROR.TYPE(IFERROR(SQRT([.D7]);LN([.D7])))", "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.Contains("<0,#VALUE!,SQRT(", formula, StringComparison.Ordinal);
        Assert.Contains("<=0,0,LN(", formula, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("#NUM!", "1/0")]
    [InlineData("[#REF!]", "NA()")]
    public async Task CompleteLogClassifierUsesFirstLiteralError(string value, string basis)
    {
        using var input = Input(Cell($"of:=ERROR.TYPE(LOG({value};{basis}))", "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.EndsWith(",_xlpm.math.nraw))", formula, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("LOG(;)", "IF(ISERROR(0)")]
    [InlineData("IFERROR(LOG(;);17)", "IFERROR(IF(ISERROR(0)")]
    [InlineData("ISERROR(LOG(;))", "ISERROR(IF(ISERROR(0)")]
    [InlineData("LOG(;2)", "_xlfn.LET(_xlpm.math.braw,2,")]
    public async Task LogWithBlankOperandsEmitsOnlyScopesWithBindings(string source, string prefix)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "", ReferenceSheets);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Cells(zip).Single().Element(S + "f")!.Value;
        Assert.StartsWith(prefix, formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("of:=SUM([$Absent.$A1]![.A1:.B2])", "explicit reference operators")]
    [InlineData("of:=SUM([.A1]:[$Absent.$B2])", "explicit reference operators")]
    [InlineData("of:=SUM(IF([.D1];[.A1];[$Absent.$A1])~[.C1])", "explicit reference operators")]
    [InlineData("of:=SUM(IF(TRUE();[.A1:.B2];[$Absent.$A1])~[.C1])", "explicit reference operators")]
    [InlineData("of:=SUM(IF(TRUE();[.A1];[$Absent.$A1])~[.C1];[.D2])", "explicit reference operators")]
    [InlineData("of:=SUM(IF(TRUE();[.A1];[$Absent.$A1])~[.C1]+1)", "explicit reference operators")]
    [InlineData("of:=SUM((IF(TRUE();[.A1];[$Absent.$A1])~[.C1])+1)", "explicit reference operators")]
    [InlineData("of:=SUM((IF(TRUE();[.A1];[$Absent.$A1])~[.C1]);NA())", "explicit reference operators")]
    [InlineData("of:=OFFSET(([.A1]~[$Absent.$A1]);[.B1];0)", "fixed positions and dimensions")]
    [InlineData("of:=OFFSET(([.A1]~[$Absent.$A1]);IF([.D2];1;NA());0)", "fixed positions and dimensions")]
    [InlineData("of:=OFFSET(([.A1]~[$Absent.$A1]);IF([.D2]>0;[.D3];NA());0)", "fixed positions and dimensions")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([$Absent.$A1:.$A2];IF([.D2]>0;1;NA());0)+1;17))", "requires a complete OFFSET argument")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([$Absent.$A1:.$A2];IF([.D2]>0;1;NA());0);17)+1)", "requires a complete IFNA argument")]
    [InlineData("of:=ERROR.TYPE(IFNA(OFFSET([$Absent.$A1:.$A2];IF([.D2]>0;1;NA());0);[.D7]))", "requires a literal or a qualified explicit error fallback")]
    [InlineData("of:=IFERROR(IFNA(NA();[$Absent.$A1]);7)", "computed selection")]
    [InlineData("of:=OFFSET([$Absent.$A1];0;0;-1;1)", "positive dimensions")]
    public async Task UnqualifiedMissingWorksheetOperandsRequireLossPermission(string source, string diagnostic)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CellTypeSharesDynamicOffsetGeometry()
    {
        using var input = Input(Cell("""of:=CELL("TYPE";OFFSET([.A3];IF([.D1];0;1);IF([.E1];0;1)))""", "string", "b"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(Cells(zip)).Element(S + "f")?.Value;
        Assert.NotNull(formula);
        Assert.Contains("OFFSET(A3,", formula, StringComparison.Ordinal);
        Assert.InRange(formula.Length, 1, 4096);
        Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
    }

    [Theory]
    [InlineData("NUMBERVALUE([.B2])", "B2")]
    [InlineData("NUMBERVALUE([.B2];[.C2];[.D2])", "B2,C2,D2")]
    [InlineData("IFERROR(NUMBERVALUE([.B2];[.C2];);-1)", "B2,C2")]
    [InlineData("SUM(NUMBERVALUE([.B2]);NUMBERVALUE([.B3]))", "B2,B3")]
    [InlineData("NUMBERVALUE([.B2])+NUMBERVALUE([.B3])", "B2,B3")]
    public async Task NumberValueRetainsLiveInputAndSeparators(string source, string expectedReferences)
    {
        using var input = Input(Cell("of:=" + source, "float", "56.25"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        foreach (var reference in expectedReferences.Split(','))
        { Assert.Contains(reference, formula.Value, StringComparison.Ordinal); }
        Assert.Contains("_xlfn.NUMBERVALUE(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.REGEXTEST(", formula.Value, StringComparison.Ordinal);
        Assert.Equal(formula.Value.IndexOf("_xlfn.LET(", StringComparison.Ordinal),
            formula.Value.LastIndexOf("_xlfn.LET(", StringComparison.Ordinal));
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal("56.25", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("1\u00a0234,50", ",", "\u00a0", true)]
    [InlineData("+001 234,50", ",", " ", true)]
    [InlineData("-1\u202f234,50", ",", "\u202f", true)]
    [InlineData("1'234.50", ".", "'", true)]
    [InlineData("1\u2019234.50", ".", "\u2019", true)]
    [InlineData("1\u066c234\u066b50", "\u066b", "\u066c", true)]
    [InlineData("123\u202f456\u202f789\u202f012,345", ",", "\u202f", true)]
    [InlineData("1234,50", ",", "\u202f", false)]
    [InlineData("12\u202f34,50", ",", "\u202f", false)]
    [InlineData("1\u00a0234,50", ",", "\u202f", false)]
    [InlineData("1,234.50", ".", ",", false)]
    [InlineData("1\u202f234,5\u202f0", ",", "\u202f", false)]
    [InlineData("\u0661\u066c\u0662\u0663\u0664\u066b\u0665\u0660", "\u066b", "\u066c", false)]
    public async Task CalcNumberValueKeepsBoundedLocalizedLiteralInNativeScalar(
        string text, string point, string group, bool direct)
    {
        var source = $"""of:=NUMBERVALUE("{text}";"{point}";"{group}")""";
        using var input = Input(Cell(source, "float", "1234.5"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await Convert(input);
        await Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Equal("1234.5", cell.Element(S + "v")?.Value);
        if (direct)
        {
            Assert.Equal($"""_xlfn.NUMBERVALUE("{text}","{point}","{group}")""", formula.Value);
        }
        else
        {
            Assert.Contains("_xlfn.REGEXTEST(", formula.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CalcLocalizedNumberValueReportsNegativeZeroRecalculation()
    {
        const string number = "-0\u202f000,00";
        const string grouping = "\u202f";
        using var input = Input(Cell($"""of:=NUMBERVALUE("{number}";",";"{grouping}")""", "float", "-0"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var partial = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, partial, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Equal("Excel recalculates this localized NUMBERVALUE negative zero as positive zero.", diagnostic.Message);

        input.Position = 0;
        using var output = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(lossy.Diagnostics));
        Assert.Equal(0, budget.Current);
        await Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        Assert.Equal($"""_xlfn.NUMBERVALUE("{number}",",","{grouping}")""", cell.Element(S + "f")?.Value);
        Assert.Equal("-0", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("TIMEVALUE([.B2])", "B2")]
    [InlineData("SUM(TIMEVALUE([.B2]);TIMEVALUE([.B3]))", "B2,B3")]
    [InlineData("TIMEVALUE([.B2])+TIMEVALUE([.B3])", "B2,B3")]
    [InlineData("IF([.D2];TIMEVALUE([.B2]);TIMEVALUE([.B3]))", "D2,B2,B3")]
    [InlineData("IFERROR(TIMEVALUE([.B2]);TIMEVALUE([.B3]))", "B2,B3")]
    public async Task TimeValueBindsLiveTextInOneScope(string source, string references)
    {
        using var input = Input(Cell("of:=" + source, "float", "0.5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        foreach (var reference in references.Split(','))
        { Assert.Equal(1, formula.Value.Split(reference, StringSplitOptions.None).Length - 1); }
        Assert.Contains("_xlfn.REGEXEXTRACT(", formula.Value, StringComparison.Ordinal);
        Assert.Equal(formula.Value.IndexOf("_xlfn.LET(", StringComparison.Ordinal),
            formula.Value.LastIndexOf("_xlfn.LET(", StringComparison.Ordinal));
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal("0.5", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("DATEVALUE([.B2])", "B2")]
    [InlineData("SUM(DATEVALUE([.B2]);DATEVALUE([.B3]))", "B2,B3")]
    [InlineData("IF([.D2];DATEVALUE([.B2]);DATEVALUE([.B3]))", "D2,B2,B3")]
    [InlineData("IFERROR(DATEVALUE(DATEVALUE([.B2]));DATEVALUE([.B3]))", "B2,B3")]
    [InlineData("MONTH(DATEVALUE([.B2]))", "B2")]
    [InlineData("DATEVALUE([.B2])+TIMEVALUE([.B3])", "B2,B3")]
    public async Task DateValueSharesTheParserAcrossLiveCalls(string source, string references)
    {
        using var input = Input(Cell("of:=" + source, "float", "45351"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        foreach (var reference in references.Split(','))
        { Assert.Contains(reference, formula.Value, StringComparison.Ordinal); }
        Assert.Equal(2, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal("45351", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Fact]
    public async Task DateValueChecksTheLimitAfterSharingBindings()
    {
        using var input = Input(Cell("of:=DATEVALUE([.B2])+DATEVALUE([.B3])+DATEVALUE([.B4])", "float", "45351"), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
    }

    [Theory]
    [InlineData("LibreOffice/26.8", "of:=ISNUMBER([.B2])", "(ISNUMBER(B2)+ISLOGICAL(B2)>0)", true)]
    [InlineData("LibreOffice/26.8", "of:=ISNUMBER([.B2])", "(ISNUMBER(B2)+ISLOGICAL(B2)>0)", false)]
    [InlineData("LibreOffice/26.8", "of:=ISLOGICAL(ISNUMBER([.B2]))", "ISLOGICAL(ISNUMBER(B2))", true)]
    [InlineData(null, "of:=ISNUMBER([.B2])", "ISNUMBER(B2)", false)]
    [InlineData("Other Spreadsheet/1", "of:=ISNUMBER([.B2])", "ISNUMBER(B2)", false)]
    public async Task DirectNumberPredicateRetainsItsFormulaAndSavedBoolean(
        string? generator, string source, string expression, bool savedValue)
    {
        using var input = Input(Cell(source, "boolean", savedValue ? "true" : "false"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Equal(expression, formula.Value);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal(savedValue ? "1" : "0", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8", "COUNT([.B2])", "B2", true)]
    [InlineData("LibreOffice/26.8", "COUNT([.B2:.B2])", "B2:B2", true)]
    [InlineData("LibreOffice/26.8", "COUNT([.$A$2:.C4])", "$A$2:C4", true)]
    [InlineData(null, "COUNT([.A2:.C4])", "COUNT(A2:C4)", false)]
    [InlineData("Other Spreadsheet/1", "COUNT([.A2:.C4])", "COUNT(A2:C4)", false)]
    [InlineData("LibreOffice/26.8", "COUNT([.A2:.C4];TRUE())", "COUNT(A2:C4,TRUE())", false)]
    [InlineData("LibreOffice/26.8", "COUNT([.A:.A])", "COUNT(A:A)", false)]
    public async Task WorksheetCountKeepsCalcLogicalCellsAndNumericCache(
        string? generator, string source, string reference, bool normalize)
    {
        using var input = Input(Cell("of:=" + source, "float", "3"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        var expected = normalize
            ? $"IF(IFERROR(ISREF({reference}),FALSE()),SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0)),COUNT({reference}))"
            : reference;
        Assert.Equal(expected, formula.Value);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("3", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8", "1+COUNT([.A2:.C4])", "1+@", true, false)]
    [InlineData("LibreOffice/26.8", "COUNT([.A2:.C4])-1", "@-1", true, false)]
    [InlineData("LibreOffice/26.8", "2*(COUNT([.A2:.C4]))", "2*(@)", true, false)]
    [InlineData("LibreOffice/26.8", "1/COUNT([.A2:.C4])", "1/@", true, false)]
    [InlineData("LibreOffice/26.8", "-COUNT([.A2:.C4])", "-@", true, false)]
    [InlineData(null, "1+COUNT([.A2:.C4])", "1+COUNT(A2:C4)", false, false)]
    [InlineData("LibreOffice/26.8", "1+COUNT([.A2:.C4];[.B2])", "1+COUNT(A2:C4,B2)", false, false)]
    [InlineData("LibreOffice/26.8", "IF(FALSE();COUNT([.A2:.C4]);23)", "IF(FALSE(),COUNT(A2:C4),23)", false, false)]
    [InlineData("LibreOffice/26.8", "COUNT([.A2:.C4])+[.B2]", "COUNT(A2:C4)+B2", false, false)]
    [InlineData("LibreOffice/26.8", "COUNT([.A2:.C4])+1", "COUNT(A2:C4)+1", false, true)]
    public async Task WorksheetCountInArithmeticKeepsItsQualifiedScalarScope(
        string? generator, string source, string expression, bool normalize, bool array)
    {
        using var input = array ? SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Formulas"><table:table-row>
              <table:table-cell table:formula="of:={source}" table:number-matrix-columns-spanned="1"
                table:number-matrix-rows-spanned="1" office:value-type="float" office:value="3"/>
            </table:table-row></table:table>
            """) : Input(Cell("of:=" + source, "float", "3"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        const string typed = "IF(IFERROR(ISREF(A2:C4),FALSE()),SUMPRODUCT(--(ISNUMBER(A2:C4)+ISLOGICAL(A2:C4)>0)),COUNT(A2:C4))";
        Assert.Equal(normalize ? expression.Replace("@", typed, StringComparison.Ordinal) : expression, formula.Value);
        Assert.Equal(array ? "array" : null, formula.Attribute("t")?.Value);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("3", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8", "IF(COUNT([.A2:.C4])>=2;[.F9];[.G9])", "IF(@>=2,F9,G9)", true)]
    [InlineData("LibreOffice/26.8", "IF(2<=COUNT([.A2:.C4]);TRUE();FALSE())", "IF(2<=@,TRUE(),FALSE())", true)]
    [InlineData("LibreOffice/26.8", "IF(COUNT([.A2:.C4])=2;1/0;NA())", "IF(@=2,1/0,NA())", true)]
    [InlineData(null, "IF(COUNT([.A2:.C4])>=2;[.F9];[.G9])", "IF(COUNT(A2:C4)>=2,F9,G9)", false)]
    [InlineData("LibreOffice/26.8", "IF(COUNT([.A2:.C4];[.B2])>=2;5;6)", "IF(COUNT(A2:C4,B2)>=2,5,6)", false)]
    [InlineData("LibreOffice/26.8", "IF(COUNT([.A:.A])>=2;5;6)", "IF(COUNT(A:A)>=2,5,6)", false)]
    [InlineData("LibreOffice/26.8", "IF(COUNT([.A2:.C4])>=2.5;5;6)", "IF(COUNT(A2:C4)>=2.5,5,6)", false)]
    [InlineData("LibreOffice/26.8", "IF(FALSE();COUNT([.A2:.C4]);23)", "IF(FALSE(),COUNT(A2:C4),23)", false)]
    [InlineData("LibreOffice/26.8", "IF(COUNT([.A2:.C4])>=2;5;6)+1", "IF(COUNT(A2:C4)>=2,5,6)+1", false)]
    public async Task WorksheetCountPredicateKeepsScalarIfBranches(
        string? generator, string source, string expression, bool normalize)
    {
        using var input = Input(Cell("of:=" + source, "float", "6"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        const string typed = "IF(IFERROR(ISREF(A2:C4),FALSE()),SUMPRODUCT(--(ISNUMBER(A2:C4)+ISLOGICAL(A2:C4)>0)),COUNT(A2:C4))";
        Assert.Equal(normalize ? expression.Replace("@", typed, StringComparison.Ordinal) : expression, formula.Value);
        Assert.Empty(formula.Attributes());
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("6", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("""IF(COUNT([.A2:.C4];[.B2])>=2;"01";"0")""", """IF(@>=2,"01","0")""", "A2:C4,B2")]
    [InlineData("IF(2<=COUNT([.A2:.C4];[.B2];[.B2]);TRUE();FALSE())", "IF(2<=@,TRUE(),FALSE())", "A2:C4,B2,B2")]
    [InlineData("""IF(COUNT([.A2:.C4];[.B2])=2;TRUE();"FALSE")""", """IF(@=2,TRUE(),"FALSE")""", "A2:C4,B2")]
    [InlineData("IF(COUNT([.A2:.C4];[.B2])>=2;[.F9];[.G9])", "IF(COUNT(A2:C4,B2)>=2,F9,G9)", null)]
    [InlineData("""IF(COUNT([.A2:.C4];[.B2])>=2;"Ready";NA())""", """IF(COUNT(A2:C4,B2)>=2,"Ready",NA())""", null)]
    [InlineData("""IF(COUNT([.A2:.C4];TRUE())>=2;"Ready";"Missing")""", """IF(COUNT(A2:C4,TRUE())>=2,"Ready","Missing")""", null)]
    public async Task WorksheetCountPredicateKeepsSeparateArgumentsForLiteralStatusArms(
        string source, string expression, string? references)
    {
        using var input = Input(Cell("of:=" + source, "string", "01"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        if (references is not null)
        {
            var terms = references.Split(',').Select(reference =>
                $"IF(IFERROR(ISREF({reference}),FALSE()),SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0)),COUNT({reference}))");
            expression = expression.Replace("@", $"SUM({string.Join(',', terms)})", StringComparison.Ordinal);
        }
        Assert.Equal(expression, formula.Value);
        Assert.Empty(formula.Attributes());
        Assert.Equal("str", cell.Attribute("t")?.Value);
        Assert.Equal("01", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("[.A2:.C4];[.B2]", "A2:C4,B2")]
    [InlineData("[.$A$2:.C4];[.E2:.E4];[.A2:.C4]", "$A$2:C4,E2:E4,A2:C4")]
    public async Task WorksheetCountKeepsSeparateLiveArguments(string source, string references)
    {
        using var input = Input(Cell("of:=COUNT(" + source + ")", "float", "6"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var terms = references.Split(',').Select(reference =>
            $"IF(IFERROR(ISREF({reference}),FALSE()),SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0)),COUNT({reference}))");
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Equal($"SUM({string.Join(',', terms)})", formula.Value);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("6", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("\"1\"", "string", "1", "str")]
    [InlineData("\"<missing\"", "string", "<missing", "str")]
    [InlineData("-1.25", "float", "-1.25", "n")]
    public async Task WorksheetCountIfErrorRetainsLiteralFallbackWithDeletionWarning(
        string fallback, string valueType, string value, string targetType)
    {
        using var input = Input(Cell($"of:=IFERROR(COUNT([.A2:.A4];[.C2]);{fallback})", valueType, value), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        Assert.Contains("Excel may return the remaining COUNT immediately after deleting", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        output.SetLength(0);
        output.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(Assert.Single(strict.Diagnostics) with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(lossy.Diagnostics));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(Cells(zip));
        var terms = new[] { "A2:A4", "C2" }.Select(reference =>
            $"IF(IFERROR(ISREF({reference}),FALSE()),SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0)),COUNT({reference}))");
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Equal($"IFERROR(SUM({string.Join(',', terms)}),{fallback})", formula.Value);
        Assert.Equal(targetType, cell.Attribute("t")?.Value);
        Assert.Equal(value, cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("[.A2];[.B2];[.C2];[.D2];[.E2];[.F2]", "[.H2];[.H3];[.H4];[.H5]", "A2,B2,C2,D2,E2,F2", "H2,H3,H4,H5")]
    [InlineData("[.A2];[.B2];[.C2];[.D2];[.E2];[.F2]", "[.H2];;[.$H$4];", "A2,B2,C2,D2,E2,F2", "H2,,$H$4,")]
    [InlineData("[.A2];[.B2];[.C2];[.D2];0;0.25", "3;-5;[.H4];1", "A2,B2,C2,D2,0,0.25", "3,-5,H4,1")]
    public async Task FutureValueComposesACompleteCalcRate(string rate, string outer, string nativeRate, string nativeOuter)
    {
        var formula = $"of:=FV(RATE({rate});{outer})";
        using var input = Input(Cell(formula, "float", "149.65"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var stored = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)stored.Attribute("t"));
        Assert.Equal("A1", (string?)stored.Attribute("ref"));
        Assert.StartsWith("IF(IFERROR(_xlfn.ORG.LIBREOFFICE.REGEX", stored.Value);
        Assert.Contains($"_xlpm.odsRate,RATE({nativeRate}),_xlpm.odsValue,FV(_xlpm.odsRate,{nativeOuter})", stored.Value);
        Assert.Contains("IF(ISERROR(_xlpm.odsRate),IF(IFERROR(ERROR.TYPE(_xlpm.odsRate)=5", stored.Value);
        Assert.Contains("_xlfn.REDUCE(", stored.Value);
        Assert.True(stored.Value.Length <= 8192);
        Assert.Equal("n", (string?)cell.Attribute("t"));
        Assert.Equal("149.65", (string?)cell.Element(S + "v"));
    }

    [Theory]
    [InlineData("FV(RATE([.A2];[.B2];[.C2];[.D2];[.E2]);[.H2];[.H3])", true)]
    [InlineData("FV(RATE([.A2];[.B2];[.C2];[.D2];[.E2];0.125+0.125);[.H2];[.H3])", true)]
    [InlineData("FV(RATE([.A2];[.B2];[.C2];[.D2];[.E2];0.25);[.H2]+1;[.H3])", true)]
    [InlineData("FV(RATE([.A2];[.B2];[.C2];[.D2];[.E2];[.F2])+1%;[.H2];[.H3])", true)]
    [InlineData("FV(RATE([.A2];[.B2];[.C2];[.D2];[.E2];[.F2]);[.H2];[.H3])+1", true)]
    [InlineData("FV(RATE([.A2];[.B2];[.C2];[.D2];[.E2];[.F2]);[.H2];[.H3])", false)]
    public async Task FutureValueRetainsAdjacentRateDiagnostics(string expression, bool calc)
    {
        using var input = Input(Cell("of:=" + expression, "float", "149.65"), "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>"); }
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("RATE in a function that combines LET scopes has no qualified recalculation mapping.",
            Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("[.G3];[.G4];[.G5];[.G6]")]
    [InlineData("[.G3];;[.$G$5];")]
    [InlineData("8;-5;[.G5]")]
    public async Task FutureValueComposesACompleteCalcIrrRate(string terms)
    {
        var formula = $"of:=FV(IRR([.A2:.A6];[.F2]);{terms})";
        using var input = Input(Cell(formula, "float", "404.305"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var stored = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)stored.Attribute("t"));
        Assert.Equal("A1", (string?)stored.Attribute("ref"));
        Assert.StartsWith("_xlfn.LET(", stored.Value);
        Assert.DoesNotContain("_xlfn.LET(", stored.Value["_xlfn.LET(".Length..], StringComparison.Ordinal);
        Assert.Contains("IF(IFERROR(ISREF(F2),FALSE()),IRR(A2:A6,F2),INDEX(0,2,1))", stored.Value, StringComparison.Ordinal);
        Assert.Contains("IF(IFERROR(ISREF(", stored.Value, StringComparison.Ordinal);
        Assert.True(stored.Value.Length <= 8192);
        Assert.Equal("n", (string?)cell.Attribute("t"));
        Assert.Equal("404.305", (string?)cell.Element(S + "v"));
    }

    [Theory]
    [InlineData("FV(IRR([.A2:.A6]);[.G3];[.G4])")]
    [InlineData("FV(IRR([.A2:.A6];[.F2])+1;[.G3];[.G4])")]
    [InlineData("FV(IRR([.A2:.B6];[.F2]);[.G3];[.G4])")]
    [InlineData("FV([.F2];[.G3];IRR([.A2:.A6];[.F2]))")]
    [InlineData("FV(IRR([.A2:.A6];[.F2]);[.G3];[.G4])+1")]
    public async Task FutureValueRetainsAdjacentIrrAreaDiagnostics(string expression)
    {
        using var input = Input(Cell("of:=" + expression, "float", "17"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("FV requires scalar arguments. Explicit areas have no qualified mapping.",
            Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true, "IFERROR(COUNT([.A2:.A4];[.C2]);FALSE())", "IFERROR(COUNT(A2:A4,C2),FALSE())")]
    [InlineData(true, "IFERROR(COUNT([.A2];[.C2]);[.B2])", "IFERROR(COUNT(A2,C2),B2)")]
    [InlineData(true, "IFERROR(COUNT([.A2];[.C2]);0)+1", "IFERROR(COUNT(A2,C2),0)+1")]
    [InlineData(true, "IFERROR(COUNT([.A2];[.C2])+1;0)", "IFERROR(COUNT(A2,C2)+1,0)")]
    [InlineData(true, "IFERROR(COUNT([.A2];7);0)", "IFERROR(COUNT(A2,7),0)")]
    [InlineData(true, "IFNA(COUNT([.A2];[.C2]);0)", "_xlfn.IFNA(COUNT(A2,C2),0)")]
    [InlineData(false, "IFERROR(COUNT([.A2];[.C2]);0)", "IFERROR(COUNT(A2,C2),0)")]
    public async Task WorksheetCountIfErrorLeavesOtherScopesOnNativeConversion(bool calc, string source, string expression)
    {
        using var input = Input(Cell("of:=" + source, "float", "2"), "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expression, Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8", "COUNT([.A2:.C4]~[.B2])", "A2:C4,B2", true)]
    [InlineData("LibreOffice/26.8", "COUNT(([.A2]~[.A2]~[.$C$3:.D7]))", "A2,A2,$C$3:D7", true)]
    [InlineData(null, "COUNT([.A2:.C4]~[.B2])", "COUNT((A2:C4,B2))", false)]
    [InlineData("LibreOffice/26.8", "COUNT([.A:.A]~[.B2])", "COUNT((A:A,B2))", false)]
    [InlineData("LibreOffice/26.8", "COUNT([.A2:.C4]~[.B2];7)", "COUNT((A2:C4,B2),7)", false)]
    public async Task WorksheetCountKeepsDirectUnionMultiplicityAndScope(
        string? generator, string source, string expression, bool normalize)
    {
        using var input = Input(Cell("of:=" + source, "float", "6"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        if (normalize)
        {
            var references = expression.Split(',');
            var tests = string.Join(',', references.Select(reference => $"ISREF({reference})"));
            var masks = string.Join(',', references.Select(reference => $"SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0))"));
            expression = $"IF(IFERROR(AND({tests}),FALSE()),SUM({masks}),0)";
        }
        Assert.Equal(expression, formula.Value);
        Assert.Empty(formula.Attributes());
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("6", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("COUNT([.A2:.C4]~[.B2])+1", "@+1")]
    [InlineData("1/COUNT([.A2:.C4]~[.B2])", "1/@")]
    [InlineData("2*(COUNT([.A2:.C4]~[.B2]))", "2*(@)")]
    [InlineData("-COUNT(([.A2:.C4]~[.B2]))", "-@")]
    [InlineData("""IF(COUNT([.A2:.C4]~[.B2])>=2;"Ready";"Missing")""", """IF(@>=2,"Ready","Missing")""")]
    [InlineData("IF(2<=COUNT([.A2:.C4]~[.B2]);TRUE();FALSE())", "IF(2<=@,TRUE(),FALSE())")]
    [InlineData("IF(COUNT([.A2:.C4]~[.B2])>=2;[.F9];[.G9])", "IF(@>=2,F9,G9)")]
    [InlineData("IF(COUNT([.A2:.C4]~[.B2])=2;17;23)", "IF(@=2,17,23)")]
    [InlineData("IF(COUNT([.A:.A]~[.B2])>=2;17;23)", "IF(COUNT((A:A,B2))>=2,17,23)")]
    [InlineData("IF(COUNT([.A2:.C4]~[.B2])>=[.F9];17;23)", "IF(COUNT((A2:C4,B2))>=F9,17,23)")]
    public async Task WorksheetCountUnionKeepsQualifiedScalarComposition(string source, string expression)
    {
        using var input = Input(Cell("of:=" + source, "float", "6"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        const string typed = "IF(IFERROR(AND(ISREF(A2:C4),ISREF(B2)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(A2:C4)+ISLOGICAL(A2:C4)>0)),SUMPRODUCT(--(ISNUMBER(B2)+ISLOGICAL(B2)>0))),0)";
        Assert.Equal(expression.Replace("@", typed, StringComparison.Ordinal), formula.Value);
        Assert.Empty(formula.Attributes());
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("6", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("COUNT([.A2]~[.C4:.C5])/COUNT([.F2:.F3]~[.H5])", "A2,C4:C5", "/", "F2:F3,H5")]
    [InlineData("COUNT([.F4]~[.H4:.H5])-COUNT([.A2]~[.C4:.C5])", "F4,H4:H5", "-", "A2,C4:C5")]
    [InlineData("COUNT([.A2]~[.A2])+COUNT([.A2:.C4]~[.B2]~[.C4:.C5])", "A2,A2", "+", "A2:C4,B2,C4:C5")]
    [InlineData("COUNT(([.A2]~[.A2])) * count([.F4]~[.H4:.H5])", "A2,A2", "*", "F4,H4:H5")]
    public async Task WorksheetCountUnionArithmeticRetainsBothEditableOperands(
        string source, string left, string operation, string right)
    {
        using var input = Input(Cell("of:=" + source, "float", "1.5"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Equal(Union(left) + operation + Union(right), formula.Value);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("1.5", cell.Element(S + "v")?.Value);

        static string Union(string authored)
        {
            var references = authored.Split(',');
            var tests = string.Join(',', references.Select(reference => $"ISREF({reference})"));
            var masks = string.Join(',', references.Select(reference => $"SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0))"));
            return $"IF(IFERROR(AND({tests}),FALSE()),SUM({masks}),0)";
        }
    }

    [Theory]
    [InlineData(false, "COUNT([.A2]~[.C4:.C5])/COUNT([.F4]~[.H4:.H5])", "COUNT((A2,C4:C5))/COUNT((F4,H4:H5))")]
    [InlineData(true, "COUNT([.A2];[.C4:.C5])/COUNT([.F4]~[.H4:.H5])", "COUNT(A2,C4:C5)/COUNT((F4,H4:H5))")]
    [InlineData(true, "COUNT([.A2]~[.C4:.C5])/COUNT([.F4]~[.H4:.H5])+1", "COUNT((A2,C4:C5))/COUNT((F4,H4:H5))+1")]
    [InlineData(true, "COUNT([.A2]~[.C4:.C5])/COUNT([.F:.F]~[.H4:.H5])", "COUNT((A2,C4:C5))/COUNT((F:F,H4:H5))")]
    public async Task WorksheetCountUnionArithmeticLeavesAdjacentScopesUnchanged(bool calc, string source, string expected)
    {
        using var input = Input(Cell("of:=" + source, "float", "1"), "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected, Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("=", true)]
    [InlineData("<>", false)]
    [InlineData("<", true)]
    [InlineData("<=", false)]
    [InlineData(">", true)]
    [InlineData(">=", false)]
    public async Task WorksheetCountUnionComparisonRetainsBothEditableOperandsAndBooleanCache(string operation, bool cached)
    {
        using var input = Input(Cell($"of:=count(([.D2:.E4]~[.D2])) {operation} COUNT([.A2]~[.A3:.B3])",
            "boolean", cached ? "true" : "false"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        const string first = "IF(IFERROR(AND(ISREF(D2:E4),ISREF(D2)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(D2:E4)+ISLOGICAL(D2:E4)>0)),SUMPRODUCT(--(ISNUMBER(D2)+ISLOGICAL(D2)>0))),0)";
        const string second = "IF(IFERROR(AND(ISREF(A2),ISREF(A3:B3)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(A2)+ISLOGICAL(A2)>0)),SUMPRODUCT(--(ISNUMBER(A3:B3)+ISLOGICAL(A3:B3)>0))),0)";
        Assert.Equal(first + operation + second, formula.Value);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal(cached ? "1" : "0", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData(false, "COUNT([.A2]~[.C4:.C5])>=COUNT([.F4]~[.H4:.H5])", "COUNT((A2,C4:C5))>=COUNT((F4,H4:H5))")]
    [InlineData(true, "COUNT([.A2];[.C4:.C5])<=COUNT([.F4]~[.H4:.H5])", "COUNT(A2,C4:C5)<=COUNT((F4,H4:H5))")]
    [InlineData(true, "COUNT([.A2]~[.C4:.C5])<>COUNT([.F:.F]~[.H4:.H5])", "COUNT((A2,C4:C5))<>COUNT((F:F,H4:H5))")]
    public async Task WorksheetCountUnionComparisonKeepsAdjacentNativeScopes(bool calc, string source, string expected)
    {
        using var input = Input(Cell("of:=" + source, "boolean", "false"), "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected, Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("(left)<right", "(@)<%")]
    [InlineData("(((left)>((right))))", "(((@)>((%))))")]
    [InlineData("left<>(right)", "@<>(%)")]
    [InlineData("IF((left<=right);\"ready\";\"missing\")", "IF((@<=%),\"ready\",\"missing\")")]
    [InlineData("IF((left)=(right);TRUE();FALSE())", "IF((@)=(%),TRUE(),FALSE())")]
    [InlineData("IF(left>=((right));FALSE();TRUE())", "IF(@>=((%)),FALSE(),TRUE())")]
    public async Task WorksheetCountUnionComparisonRetainsTransparentGroupsAndLiteralStatusArms(string source, string expected)
    {
        const string left = "IF(IFERROR(AND(ISREF(A2),ISREF(C4:C5)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(A2)+ISLOGICAL(A2)>0)),SUMPRODUCT(--(ISNUMBER(C4:C5)+ISLOGICAL(C4:C5)>0))),0)";
        const string right = "IF(IFERROR(AND(ISREF(F4),ISREF(H4:H5)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(F4)+ISLOGICAL(F4)>0)),SUMPRODUCT(--(ISNUMBER(H4:H5)+ISLOGICAL(H4:H5)>0))),0)";
        using var input = Input(Cell("of:=" + source.Replace("left", "COUNT([.A2]~[.C4:.C5])", StringComparison.Ordinal)
            .Replace("right", "COUNT([.F4]~[.H4:.H5])", StringComparison.Ordinal), "boolean", "true"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        Assert.Equal(expected.Replace("@", left, StringComparison.Ordinal).Replace("%", right, StringComparison.Ordinal),
            cell.Element(S + "f")?.Value);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal("1", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("IF(left>right;[.F9];TRUE())", "IF(@>%,F9,TRUE())")]
    [InlineData("IF(left>right;\"TRUE\";FALSE())", "IF(@>%,\"TRUE\",FALSE())")]
    [InlineData("(left>right)+1", "(@>%)+1")]
    [InlineData("IF(left+1>right;TRUE();FALSE())", "IF(@+1>%,TRUE(),FALSE())")]
    public async Task WorksheetCountUnionComparisonKeepsUnqualifiedScalarConsumersNative(string source, string expected)
    {
        using var input = Input(Cell("of:=" + source.Replace("left", "COUNT([.A2]~[.C4:.C5])", StringComparison.Ordinal)
            .Replace("right", "COUNT([.F4]~[.H4:.H5])", StringComparison.Ordinal), "boolean", "false"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected.Replace("@", "COUNT((A2,C4:C5))", StringComparison.Ordinal)
            .Replace("%", "COUNT((F4,H4:H5))", StringComparison.Ordinal), Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("NOT(((left)>(right)))", "NOT(((@)>(%)))", true)]
    [InlineData("N(left<>right)", "N(@<>%)", false)]
    [InlineData("NOT(right<=((left)))", "NOT(%<=((@)))", true)]
    [InlineData("N((right)>left)", "N((%)>@)", false)]
    public async Task WorksheetCountUnionComparisonRetainsWholeCellNotAndNumber(string source, string expected, bool logical)
    {
        const string left = "IF(IFERROR(AND(ISREF(A2),ISREF(C4:C5)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(A2)+ISLOGICAL(A2)>0)),SUMPRODUCT(--(ISNUMBER(C4:C5)+ISLOGICAL(C4:C5)>0))),0)";
        const string right = "IF(IFERROR(AND(ISREF(F4),ISREF(H4:H5)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(F4)+ISLOGICAL(F4)>0)),SUMPRODUCT(--(ISNUMBER(H4:H5)+ISLOGICAL(H4:H5)>0))),0)";
        using var input = Input(Cell("of:=" + source.Replace("left", "COUNT([.A2]~[.C4:.C5])", StringComparison.Ordinal)
            .Replace("right", "COUNT([.F4]~[.H4:.H5])", StringComparison.Ordinal),
            logical ? "boolean" : "float", logical ? "true" : "1"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        Assert.Equal(expected.Replace("@", left, StringComparison.Ordinal).Replace("%", right, StringComparison.Ordinal),
            cell.Element(S + "f")?.Value);
        Assert.Equal(logical ? "b" : "n", cell.Attribute("t")?.Value);
        Assert.Equal("1", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData(true, "N(left>right)+1", "N(@>%)+1")]
    [InlineData(true, "NOT(N(left>right))", "NOT(N(@>%))")]
    [InlineData(false, "N(left>right)", "N(@>%)")]
    [InlineData(true, "NOT(left>(right+1))", "NOT(@>(%+1))")]
    public async Task WorksheetCountUnionComparisonKeepsOtherUnaryContextsNative(bool calc, string source, string expected)
    {
        using var input = Input(Cell("of:=" + source.Replace("left", "COUNT([.A2]~[.C4:.C5])", StringComparison.Ordinal)
            .Replace("right", "COUNT([.F4]~[.H4:.H5])", StringComparison.Ordinal), "float", "1"), "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected.Replace("@", "COUNT((A2,C4:C5))", StringComparison.Ordinal)
            .Replace("%", "COUNT((F4,H4:H5))", StringComparison.Ordinal), Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("AND(left>right;otherRight<=otherLeft)", "AND(@>%,&<=^)", true)]
    [InlineData("OR(((otherLeft)<>(otherRight));right>=left)", "OR(((^)<>(&)),%>=@)", false)]
    public async Task WorksheetCountUnionComparisonsKeepWholeCellLogicalConnectives(string source, string expected, bool cached)
    {
        using var input = LogicalCountPairInput(source, cached, calc: true);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Equal(expected.Replace("@", Count("A2", "C4:C5"), StringComparison.Ordinal)
            .Replace("%", Count("F4", "H4:H5"), StringComparison.Ordinal)
            .Replace("^", Count("P2", "Q4:Q5"), StringComparison.Ordinal)
            .Replace("&", Count("R4", "T4:T5"), StringComparison.Ordinal), formula.Value);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal(cached ? "1" : "0", cell.Element(S + "v")?.Value);

    }

    [Theory]
    [InlineData("IF((AND(left>right;otherRight<=otherLeft));\"ready\";\"missing\")",
        "IF((AND(@>%,&<=^)),\"ready\",\"missing\")", "string", "ready", "str", "ready")]
    [InlineData("IF(OR(otherLeft>otherRight;left>right);FALSE();TRUE())",
        "IF(OR(^>&,@>%),FALSE(),TRUE())", "boolean", "false", "b", "0")]
    [InlineData("IF(OR(otherLeft>otherRight;left>right);-17.5;0)",
        "IF(OR(^>&,@>%),-17.5,0)", "float", "-17.5", "n", "-17.5")]
    [InlineData("IF(AND(left>right;otherRight<=otherLeft);\"ready\";NA())",
        "IF(AND(@>%,&<=^),\"ready\",NA())", "string", "ready", "str", "ready")]
    [InlineData("IF(OR(otherLeft>otherRight;left>right);1/0;\"missing\")",
        "IF(OR(^>&,@>%),1/0,\"missing\")", "string", "missing", "str", "missing")]
    [InlineData("IF(AND(left>right;otherRight<=otherLeft);NA();1/0)",
        "IF(AND(@>%,&<=^),NA(),1/0)", "string", "#N/A", "str", "#N/A")]
    public async Task WorksheetCountLogicalConditionKeepsQualifiedLiteralResults(string source, string expected,
        string sourceType, string sourceValue, string targetType, string targetValue)
    {
        using var input = LogicalCountPairInput(source, sourceType, sourceValue, calc: true);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Equal(expected.Replace("@", Count("A2", "C4:C5"), StringComparison.Ordinal)
            .Replace("%", Count("F4", "H4:H5"), StringComparison.Ordinal)
            .Replace("^", Count("P2", "Q4:Q5"), StringComparison.Ordinal)
            .Replace("&", Count("R4", "T4:T5"), StringComparison.Ordinal), formula.Value);
        Assert.Equal(targetType, cell.Attribute("t")?.Value);
        Assert.Equal(targetValue, cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("IF(AND(left>right;otherLeft>otherRight);\"TRUE\";FALSE())", "IF(AND(@>%,^>&),\"TRUE\",FALSE())")]
    [InlineData("IF(OR(left>right;otherLeft>otherRight);NA();TRUE())", "IF(OR(@>%,^>&),NA(),TRUE())")]
    [InlineData("IF(AND(left>right;otherLeft>otherRight);1/0;FALSE())", "IF(AND(@>%,^>&),1/0,FALSE())")]
    [InlineData("IF(OR(left>right;otherLeft>otherRight);[.F9];[.G9])", "IF(OR(@>%,^>&),F9,G9)")]
    [InlineData("IF(AND(left>right;otherLeft>otherRight)=TRUE();\"ready\";\"missing\")",
        "IF(AND(@>%,^>&)=TRUE(),\"ready\",\"missing\")")]
    [InlineData("N(IF(AND(left>right;otherLeft>otherRight);TRUE();FALSE()))", "N(IF(AND(@>%,^>&),TRUE(),FALSE()))")]
    public async Task WorksheetCountLogicalConditionKeepsOtherIfConsumersNative(string source, string expected)
    {
        using var input = LogicalCountPairInput(source, cached: false, calc: true);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected.Replace("@", "COUNT((A2,C4:C5))", StringComparison.Ordinal)
            .Replace("%", "COUNT((F4,H4:H5))", StringComparison.Ordinal)
            .Replace("^", "COUNT((P2,Q4:Q5))", StringComparison.Ordinal)
            .Replace("&", "COUNT((R4,T4:T5))", StringComparison.Ordinal), Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    private static string Count(string first, string second)
        => $"IF(IFERROR(AND(ISREF({first}),ISREF({second})),FALSE()),SUM({Mask(first)},{Mask(second)}),0)";

    private static string Mask(string reference) => $"SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0))";

    [Theory]
    [InlineData("IF(AND(left>right;otherRight<=otherLeft);N([.X9]);-12.5)",
        "IF(AND(@>%,&<=^),IF(IFERROR(ISREF(X9),FALSE()),N(X9),INDEX(0,2,1)),-12.5)", "-12.5")]
    [InlineData("IF(OR(otherLeft>otherRight;left>right);0;N([.$X$9]))",
        "IF(OR(^>&,@>%),0,IF(IFERROR(ISREF($X$9),FALSE()),N($X$9),INDEX(0,2,1)))", "0")]
    public async Task WorksheetCountLogicalConditionKeepsLiveNumericArmWithinSelection(string source, string expected, string cached)
    {
        using var input = LogicalCountPairInput(source, "float", cached, calc: true);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        Assert.Equal(expected.Replace("@", Count("A2", "C4:C5"), StringComparison.Ordinal)
            .Replace("%", Count("F4", "H4:H5"), StringComparison.Ordinal)
            .Replace("^", Count("P2", "Q4:Q5"), StringComparison.Ordinal)
            .Replace("&", Count("R4", "T4:T5"), StringComparison.Ordinal), cell.Element(S + "f")?.Value);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal(cached, cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("[.X9];0", "X9,0")]
    [InlineData("T([.X9]);\"missing\"", "T(X9),\"missing\"")]
    [InlineData("N([.X9]);\"missing\"", "N(X9),\"missing\"")]
    [InlineData("N([.X9])+1;0", "N(X9)+1,0")]
    [InlineData("N([.X9]);N([.Y9])", "N(X9),N(Y9)")]
    [InlineData("NA();N([.X9])", "NA(),N(X9)")]
    public async Task WorksheetCountLogicalConditionLeavesOtherLiveArmsNative(string source, string expected)
    {
        using var input = LogicalCountPairInput("IF(AND(left>right;otherLeft>otherRight);" + source + ")", "float", "0", calc: true);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("IF(AND(COUNT((A2,C4:C5))>COUNT((F4,H4:H5)),COUNT((P2,Q4:Q5))>COUNT((R4,T4:T5))),"
            + expected + ")", Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData(true, "AND(left>right;NA())", "AND(@>%,NA())")]
    [InlineData(true, "OR(left>right;otherLeft>otherRight;TRUE())", "OR(@>%,^>&,TRUE())")]
    [InlineData(true, "N(AND(left>right;otherLeft>otherRight))", "N(AND(@>%,^>&))")]
    [InlineData(true, "AND(left>right;otherLeft>otherRight)=TRUE()", "AND(@>%,^>&)=TRUE()")]
    [InlineData(false, "AND(left>right;otherLeft>otherRight)", "AND(@>%,^>&)")]
    public async Task WorksheetCountUnionComparisonsKeepUnqualifiedLogicalConnectivesNative(bool calc, string source, string expected)
    {
        using var input = LogicalCountPairInput(source, cached: false, calc);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected.Replace("@", "COUNT((A2,C4:C5))", StringComparison.Ordinal)
            .Replace("%", "COUNT((F4,H4:H5))", StringComparison.Ordinal)
            .Replace("^", "COUNT((P2,Q4:Q5))", StringComparison.Ordinal)
            .Replace("&", "COUNT((R4,T4:T5))", StringComparison.Ordinal), Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Fact]
    public async Task WorksheetCountUnionLogicalConnectiveChecksBothArgumentsBeforeDiagnosingALimit()
    {
        var left = string.Join('~', Enumerable.Repeat("[.A2]", 57));
        var right = string.Join('~', Enumerable.Repeat("[.$BB$2]", 78));
        var first = $"COUNT({left})<=COUNT({right})";
        using var input = LogicalCountPairInput($"AND({first};TRUE())", cached: true, calc: true);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(Cells(zip)).Element(S + "f"));
        Assert.StartsWith("AND(COUNT((", formula.Value, StringComparison.Ordinal);
        Assert.EndsWith(",TRUE())", formula.Value, StringComparison.Ordinal);
    }

    private static MemoryStream LogicalCountPairInput(string source, bool cached, bool calc)
        => LogicalCountPairInput(source, "boolean", cached ? "true" : "false", calc);

    private static MemoryStream LogicalCountPairInput(string source, string type, string value, bool calc)
    {
        // Replace the longer placeholders first because they contain "left" and "right".
        var input = Input(Cell("of:=" + source.Replace("otherLeft", "COUNT([.P2]~[.Q4:.Q5])", StringComparison.Ordinal)
            .Replace("otherRight", "COUNT([.R4]~[.T4:.T5])", StringComparison.Ordinal)
            .Replace("left", "COUNT([.A2]~[.C4:.C5])", StringComparison.Ordinal)
            .Replace("right", "COUNT([.F4]~[.H4:.H5])", StringComparison.Ordinal), type, value), "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>"); }
        return input;
    }

    [Theory]
    [InlineData("<", false)]
    [InlineData("<=", true)]
    public async Task WorksheetCountUnionComparisonBudgetsTheEntireOperator(string comparison, bool overlength)
    {
        var left = string.Join('~', Enumerable.Repeat("[.A2]", 57));
        var right = string.Join('~', Enumerable.Repeat("[.$BB$2]", 78));
        using var input = Input(Cell($"of:=COUNT({left}){comparison}COUNT({right})", "boolean", "true"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        if (!overlength)
        {
            using var output = await Convert(input);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Equal(8192, Assert.IsType<XElement>(Assert.Single(Cells(zip)).Element(S + "f")).Value.Length);
            return;
        }

        using var partial = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, partial, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("8192-character bound", Assert.Single(strict.Diagnostics).Message, StringComparison.Ordinal);

        input.Position = 0;
        using var fallback = new MemoryStream();
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, fallback, new(UnsupportedContentHandling.AllowLossy), budget, warnings, CancellationToken.None);
        Assert.Contains("Lossy conversion retains native COUNT", Assert.Single(warnings.Diagnostics).Message);
        using var fallbackZip = new ZipArchive(fallback, ZipArchiveMode.Read, true);
        var expectedLeft = string.Join(',', Enumerable.Repeat("A2", 57));
        var expectedRight = string.Join(',', Enumerable.Repeat("$BB$2", 78));
        Assert.Equal($"COUNT(({expectedLeft}))<=COUNT(({expectedRight}))", Assert.Single(Cells(fallbackZip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData(true, "COUNT([.A2:.C4])>=2", "range>=2")]
    [InlineData(true, "(2<=COUNT([.A2:.C4];[.B2]))", "(2<=SUM(range,cell))")]
    [InlineData(true, "COUNT([.A2:.C4]~[.B2])<>2", "IF(IFERROR(AND(ISREF(A2:C4),ISREF(B2)),FALSE()),SUM(SUMPRODUCT(--(ISNUMBER(A2:C4)+ISLOGICAL(A2:C4)>0)),SUMPRODUCT(--(ISNUMBER(B2)+ISLOGICAL(B2)>0))),0)<>2")]
    [InlineData(false, "COUNT([.A2:.C4])>=2", "COUNT(A2:C4)>=2")]
    [InlineData(true, "COUNT([.A2:.C4])>=2.5", "COUNT(A2:C4)>=2.5")]
    [InlineData(true, "COUNT([.A:.A])>=2", "COUNT(A:A)>=2")]
    [InlineData(true, "COUNT([.A2:.C4];1)>=2", "COUNT(A2:C4,1)>=2")]
    public async Task WorksheetCountComparisonKeepsBooleanResultAndReferenceScope(bool calc, string source, string expression)
    {
        using var input = Input(Cell("of:=" + source, "boolean", "true"), "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal(expression.Replace("range", TypedCount("A2:C4"), StringComparison.Ordinal)
            .Replace("cell", TypedCount("B2"), StringComparison.Ordinal), formula.Value);
        Assert.Empty(formula.Attributes());
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal("1", cell.Element(S + "v")?.Value);

        static string TypedCount(string reference) =>
            $"IF(IFERROR(ISREF({reference}),FALSE()),SUMPRODUCT(--(ISNUMBER({reference})+ISLOGICAL({reference})>0)),COUNT({reference}))";
    }

    [Fact]
    public async Task OverlengthWorksheetCountComparisonUsesNativeCountOnlyWithLossPermission()
        => await AssertOverlengthWorksheetCount("@>=1", "@>=1");

    [Fact]
    public async Task OverlengthWorksheetCountUsesNativeCountOnlyWithLossPermission()
        => await AssertOverlengthWorksheetCount("@", "@");

    [Fact]
    public async Task OverlengthStatusCountUsesNativeCountOnlyWithLossPermission()
        => await AssertOverlengthWorksheetCount("""IF(@>=1;"Ready";"Missing")""", """IF(@>=1,"Ready","Missing")""");

    private static async Task AssertOverlengthWorksheetCount(string authored, string expected)
    {
        var arguments = Enumerable.Repeat("[.A2:.C4]", 100);
        using var input = Input(Cell("of:=" + authored.Replace("@", $"COUNT({string.Join(';', arguments)})", StringComparison.Ordinal),
            "float", "5"), "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        Assert.Contains("8192", Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        output.SetLength(0);
        output.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Contains("Lossy conversion retains native COUNT", Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(Cells(zip));
        Assert.Equal(expected.Replace("@", $"COUNT({string.Join(',', Enumerable.Repeat("A2:C4", 100))})",
            StringComparison.Ordinal), cell.Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8", """of:=IF(ISNUMBER([.B2]);[.B2]*2;"n/a")""",
        """IF((ISNUMBER(B2)+ISLOGICAL(B2)>0),B2*2,"n/a")""")]
    [InlineData("LibreOffice/26.8", "of:=IF(ISNUMBER([.B2]);[.C2];-[.D2])",
        "IF((ISNUMBER(B2)+ISLOGICAL(B2)>0),C2,-D2)")]
    [InlineData("LibreOffice/26.8", "of:=IF(ISNUMBER([.B2]);[.C2]*2;0)", "IF(ISNUMBER(B2),C2*2,0)")]
    [InlineData(null, "of:=IF(ISNUMBER([.B2]);[.C2];-[.D2])", "IF(ISNUMBER(B2),C2,-D2)")]
    [InlineData("Other Spreadsheet/1", "of:=IF(ISNUMBER([.B2]);[.C2];-[.D2])", "IF(ISNUMBER(B2),C2,-D2)")]
    public async Task WorksheetNumberGuardRespectsProducer(string? generator, string source, string expression)
    {
        using var input = Input(Cell(source, "float", "1"), "");
        if (generator is not null) { MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>"); }
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expression, Assert.Single(Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("of:=([.A2]+0)=[.B2]", "_xlfn.ISFORMULA(A2)")]
    [InlineData("of:=([.A2]-[.B2])=0", "STANDARDIZE(")]
    [InlineData("of:=([.A2]&\"\")=\"X\"", "EXACT(")]
    [InlineData("of:=(\"\"+1)=[.A2]", "TRIM(\"\")")]
    [InlineData("of:=(([.A2]+1)^2)>[.B2]", "_xlfn.ISFORMULA(A2)")]
    [InlineData("of:=(([.A2]+1)^[.B2])>1", "_xlpm.pw0.bop.v1")]
    public async Task ComputedComparisonsKeepScalarBindingsAndTheSavedBoolean(string source, string expected)
    {
        using var input = Input(Cell(source, "boolean", "true"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.StartsWith("(_xlfn.LET(", formula.Value, StringComparison.Ordinal);
        Assert.Equal(formula.Value.IndexOf("_xlfn.LET(", StringComparison.Ordinal),
            formula.Value.LastIndexOf("_xlfn.LET(", StringComparison.Ordinal));
        Assert.Contains(expected, formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.ISFORMULA(\"\")", formula.Value, StringComparison.Ordinal);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal("1", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Fact]
    public async Task ComputedComparisonCombinesWithSharedWorksheetComparisons()
    {
        using var input = Input(Cell("of:=AND(([.A2]+0)=1;[.A2]=[.B2];[.B2]=[.A2])", "boolean", "false"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Equal(formula.Value.IndexOf("_xlfn.LET(", StringComparison.Ordinal),
            formula.Value.LastIndexOf("_xlfn.LET(", StringComparison.Ordinal));
        Assert.Contains("_xlfn.ISFORMULA(A2)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("INDEX(_xlpm.sceq,2)=0", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("+1", 14)]
    [InlineData("+[.B2]-[.A2]", 4)]
    public async Task LongScalarArithmeticComparisonsFitTheNativeFormula(string terms, int repetitions)
    {
        var sum = "[.A2]" + string.Concat(Enumerable.Repeat(terms, repetitions));
        using var input = Input(Cell($"of:=({sum})=0", "boolean", "false"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.Contains("A2", formula.Value, StringComparison.Ordinal);
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal("0", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("IF([.C2];[.A2])=[.B2]", ",A2,0)")]
    [InlineData("IF([.C2];;[.A2])=[.B2]", ",2,IF(ISBLANK(A2),2,1))")]
    [InlineData("[.B2]<IF([.C2]>2;[.A2];2/[.D2])", "IFERROR(N(C2),0)")]
    [InlineData("CHOOSE([.C2];IF([.D2];[.A2];2);NA())<>[.B2]", "#N/A")]
    [InlineData("IFERROR([.A2];[.C2])=[.B2]", "IF(ISBLANK(C2),2,1)")]
    [InlineData("[.B2]<=IFNA(2/[.D2];[.A2])", "ISNA(_xlpm.")]
    [InlineData("IFERROR(IFNA([.A2];[.C2]);2/[.D2])=[.B2]", "ISNA(_xlpm.")]
    public async Task ConditionalComparisonsKeepTheSelectedReferenceAndSavedBoolean(string source, string expected)
    {
        using var input = Input(Cell("of:=" + source, "boolean", "false"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.StartsWith("(_xlfn.LET(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("IF(ISBLANK(A2),2,1)", formula.Value, StringComparison.Ordinal);
        Assert.Contains(expected, formula.Value, StringComparison.Ordinal);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal("0", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("INDEX([.$B$2:.$B$3];[.$D$2];1)=[.$E$2]", "$B$2:$B$3", true)]
    [InlineData("IFERROR(INDEX([.$B$2:.$D$2];[.$E$2]);[.$F$2])<>[.$G$2]", "$B$2:$D$2", false)]
    [InlineData("INDEX([.$B$2];1;1)>[.$E$2]", "$B$2", false)]
    [InlineData("CHOOSE([.$H$2];INDEX([.$B$160:.$D$160];[.$D$2];[.$E$2]);INDEX([.$D$160:.$D$162];[.$D$2];[.$E$2]))=[.$F$2]",
        "$B$160:$D$160", true)]
    [InlineData("IFERROR(INDEX([.$D$160:.$F$162];2/[.$E$2];2/[.$F$2]);[.$H$2])=[.$G$2]", "$D$160:$F$162", true)]
    public async Task IndexComparisonsKeepTheSelectedReferenceAndSavedBoolean(string source, string range, bool array)
    {
        using var input = Input(Cell("of:=" + source, "boolean", "true"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal(array ? "array" : null, formula.Attribute("t")?.Value);
        Assert.Contains($"ISBLANK(INDEX({range},", formula.Value, StringComparison.Ordinal);
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal("1", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("AND", 4)]
    [InlineData("IF", 2)]
    public async Task MultipleIndexComparisonsFitOneFormulaAndKeepTheSavedBoolean(string function, int count)
    {
        var predicates = Enumerable.Range(0, count).Select(index =>
        {
            var row = function == "IF" ? index + 2 : 2;
            return $"INDEX([.${(char)('D' + index * 4)}$100:.${(char)('F' + index * 4)}$102];[.$A${row}];[.$C${index + 2}])=[.$C$7]";
        });
        var expression = function == "IF" ? $"IF({string.Join(';', predicates)};FALSE())" : $"AND({string.Join(';', predicates)})";
        await ValidateBooleanArrayFormula(expression, savedValue: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndexErrorFallbacksInIfArmsFitOneFormulaAndKeepTheSavedBoolean(bool bothArms)
    {
        const string first = "INDEX([.$D$160:.$F$162];[.$A$2];[.$C$2])";
        const string second = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$3])";
        const string fallback = $"IFERROR({second};[.$D$161])=[.$C$7]";
        var expression = bothArms
            ? $"IF([.$C$2]=0;IFNA({first};[.$C$161])=[.$C$7];{fallback})"
            : $"IF({first}=[.$C$7];{fallback};FALSE())";
        await ValidateBooleanArrayFormula(expression, savedValue: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GuardedAndEagerIndexComparisonsFitOneFormula(bool separateConditions)
    {
        const string first = "INDEX([.$D$160:.$F$162];[.$A$2];[.$C$2])";
        const string thenIndex = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$2])";
        const string elseIndex = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$3])";
        const string last = "INDEX([.$L$160:.$N$162];[.$A$2];[.$C$3])";
        const string predicate = "[.$C$2]=0";
        var then = $"IFERROR({(separateConditions ? elseIndex : thenIndex)};[.$D$161])=[.$C$7]";
        const string otherwise = $"IFNA({elseIndex};[.$D$161])=[.$C$7]";
        var expression = separateConditions
            ? $"OR(IF({predicate};{then};FALSE());IF([.$C$3]=0;TRUE();{otherwise});{last}=2)"
            : $"AND({first}=0;IF({predicate};{then};{otherwise});{last}=2)";
        await ValidateBooleanArrayFormula(expression, savedValue: false);
    }

    [Fact]
    public async Task IndexOrdinalUsedByTwoGuardedArmsFitsWithEagerPositions()
    {
        const string guarded = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$7])";
        const string eager = "INDEX([.$L$160:.$N$162];[.$A$2];[.$C$3])";
        const string first = $"IF([.$C$2]=0;IFERROR({guarded};[.$C$160])=[.$C$7];FALSE())";
        const string second = $"IF([.$C$3]=0;TRUE();IFNA({guarded};[.$C$161])=[.$C$7])";
        await ValidateBooleanArrayFormula($"OR({first};{second};{eager}=2)", savedValue: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedIndexFallbacksFitOneBooleanArrayFormula(bool indexedAlternate)
    {
        const string first = "INDEX([.$D$160:.$F$162];[.$A$2];[.$C$2])";
        const string primary = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$2])";
        const string alternate = "INDEX([.$L$160:.$N$162];[.$A$2];[.$C$2])";
        var fallback = $"IFERROR({primary};IFNA({(indexedAlternate ? alternate : "[.$C$7]")};[.$C$161]))=[.$C$7]";
        var formula = indexedAlternate ? $"IF({first}=[.$C$7];{fallback};FALSE())"
            : $"AND({first}=0;{fallback};{alternate}=2)";
        await ValidateBooleanArrayFormula(formula, savedValue: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedIndexFallbackHandlersFitOneBooleanArrayFormula(bool guarded)
    {
        const string first = "INDEX([.$D$160:.$F$162];[.$A$2];[.$C$2])";
        const string second = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$2])";
        const string last = "INDEX([.$L$160:.$N$162];[.$A$2];[.$C$3])";
        const string selected = "CHOOSE([.$C$3];[.$C$160];IFNA([.$C$7];[.$C$161]))";
        var formula = guarded ? $"IF({first}=[.$C$7];{second}=IFERROR(NA();{selected});FALSE())"
            : $"AND({first}=0;IFERROR({second};{selected})=[.$C$7];{last}=2)";
        await ValidateBooleanArrayFormula(formula, savedValue: false);
    }

    [Fact]
    public async Task BothNestedFallbackArmsFitWithEagerIndexComparisons()
    {
        const string first = "INDEX([.$D$160:.$F$162];[.$A$2];[.$C$2])";
        const string second = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$2])";
        const string third = "INDEX([.$H$160:.$J$162];[.$A$2];[.$C$3])";
        const string last = "INDEX([.$L$160:.$N$162];[.$A$2];[.$C$3])";
        const string then = $"IFERROR({second};IFNA([.$C$7];[.$C$161]))=[.$C$7]";
        const string otherwise = $"IFNA({third};IFERROR([.$C$7];[.$D$161]))<>[.$C$2]";
        await ValidateBooleanArrayFormula($"AND({first}=0;IF([.$C$2]=0;{then};{otherwise});{last}=2)", savedValue: false);
    }

    private static async Task ValidateBooleanArrayFormula(string expression, bool savedValue)
    {
        using var input = Input(Cell("of:=" + expression, "boolean", savedValue ? "true" : "false"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Equal("A1", formula.Attribute("ref")?.Value);
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal("b", cell.Attribute("t")?.Value);
        Assert.Equal(savedValue ? "1" : "0", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData(48, false, false, false)]
    [InlineData(60, false, false, true)]
    [InlineData(60, true, false, true)]
    [InlineData(60, true, true, true)]
    public async Task LongConditionalChainsFitInScalarComparisons(int tests, bool twoChains, bool computedBranch, bool array)
    {
        var left = Chain("C", "A", tests, false);
        var right = twoChains ? Chain("E", "D", tests, computedBranch) : "[.$D$1]";
        var comparison = $"{left}={right}";
        if (twoChains && !computedBranch) { comparison = $"(({comparison}))"; }
        using var input = Input(Cell($"of:={comparison}", "boolean", "false"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal(array ? "array" : null, formula.Attribute("t")?.Value);
        Assert.Contains($"$C${tests}", formula.Value, StringComparison.Ordinal);
        Assert.Contains($"$A${tests}", formula.Value, StringComparison.Ordinal);
        Assert.Contains(twoChains ? $"$E${tests}" : "$D$1", formula.Value, StringComparison.Ordinal);
        if (computedBranch) { Assert.Contains("(2)/(", formula.Value, StringComparison.Ordinal); }
        Assert.Equal("0", cell.Element(S + "v")?.Value);
        await Validate(output);

        static string Chain(string test, string value, int count, bool computed)
        {
            var expression = "2";
            for (var index = count; index >= 1; index--)
            {
                var branch = $"[.${value}${index}]";
                if (computed && index == count) { branch = "2/" + branch; }
                expression = $"IF([.${test}${index}];{branch};{expression})";
            }
            return expression;
        }
    }

    [Fact]
    public async Task ComparisonWith254LiveChoicesFitsWithoutRepeatingEveryCellAddress()
    {
        var choices = string.Join(';', Enumerable.Range(1, 254).Select(index => $"[.$A${index}]"));
        using var input = Input(Cell($"of:=CHOOSE([.$E$1];{choices})=[.$D$1]", "boolean", "true"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Empty(formula.Attributes());
        Assert.Contains("$A$254", formula.Value, StringComparison.Ordinal);
        Assert.Equal(formula.Value.IndexOf("$A$254", StringComparison.Ordinal), formula.Value.LastIndexOf("$A$254", StringComparison.Ordinal));
        Assert.Equal("1", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Fact]
    public async Task ComparingTwoLongErrorFallbackChainsFitsTheFormulaLimit()
    {
        var left = Chain("A");
        var right = Chain("D");
        using var input = Input(Cell($"of:={left}={right}", "boolean", "false"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Empty(formula.Attributes());
        Assert.Contains("ISERROR($A$63)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ISNA($D$64)", formula.Value, StringComparison.Ordinal);
        Assert.Equal("0", cell.Element(S + "v")?.Value);
        await Validate(output);

        static string Chain(string column)
        {
            var expression = "2";
            for (var index = 64; index >= 1; index--)
            {
                var function = index % 2 == 0 ? "IFNA" : "IFERROR";
                expression = $"{function}([.${column}${index}];{expression})";
            }
            return expression;
        }
    }

    [Theory]
    [InlineData("TRUE()", "7", "boolean", "true", "b", "1")]
    [InlineData("\"label\"", "FALSE()", "string", "label", "str", "label")]
    public async Task MixedIfSharesRepeatedComparisonsInsideItsCondition(string whenTrue, string whenFalse,
        string sourceType, string sourceValue, string targetType, string targetValue)
    {
        var comparisons = string.Join(';', Enumerable.Repeat("[.A2]=[.B2];[.A2]<=[.B2]", 28));
        using var input = Input(Cell($"of:=(IF(AND({comparisons});{whenTrue};{whenFalse}))", sourceType, sourceValue), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Empty(formula.Attributes());
        Assert.StartsWith("(IF((_xlfn.LET(_xlpm.scl,A2,_xlpm.scr,B2,", formula.Value, StringComparison.Ordinal);
        Assert.Contains("1-EXACT(_xlpm.scl,_xlpm.scr)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("AND(_xlpm.sceq=0,_xlpm.sco<=0,", formula.Value, StringComparison.Ordinal);
        Assert.EndsWith($"*1=1),{whenTrue},{whenFalse}))", formula.Value, StringComparison.Ordinal);
        Assert.Equal(targetType, cell.Attribute("t")?.Value);
        Assert.Equal(targetValue, cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Fact]
    public async Task FinanceKeepsDynamicIndexOfAnExistingScalarOperand()
    {
        using var input = Input(Cell("of:=FV(INDEX([.B1];[.C1];1);3;-10;-100)", "float", "100"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Contains("INDEX(B1,C1,1)", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=SUMPRODUCT(SLN(INDEX([.B1:.D3];2;2);[.F1];5)^1)", "ISREF(INDEX(B1:D3,2,2))")]
    [InlineData("of:=SLN(100;10;INDEX([.B1:.D3];2147483648;32768))",
        "INDEX(B1:D3,IF(2147483648<=2147483647,2147483648,#VALUE!),IF(32768<=32767,32768,#VALUE!))")]
    public async Task FinanceIndexKeepsReferenceAndOrdinalErrorRules(string source, string expected)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Contains(expected, formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=FV(INDEX([.B1:.B3];0;1);4;-50;-500)", "B1:B3")]
    [InlineData("of:=NPER(0.05;INDEX([.B1:.B3];[.C1]+0;1);100)", "C1")]
    [InlineData("of:=VDB(100;10;5;1;4;2;INDEX([.B1:.D1];2))", "B1:D1")]
    [InlineData("of:=SLN(100;10;INDEX([.B1:.D3]))", "B1:D3")]
    [InlineData("of:=SLN(100;10;INDEX([.B1:.D1];2;))", "B1:D1")]
    public async Task FinanceIndexProjectsLivePositionsInScalarWorksheetFormulas(string source, string operand)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains(operand, formula.Value, StringComparison.Ordinal);
        Assert.Contains("ROW()", formula.Value, StringComparison.Ordinal);
        Assert.Contains("COLUMN()", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("ISEVEN", "INDEX([.B1:.D3];[.E1];0)", "E1")]
    [InlineData("ISODD", "INDEX([.B1:.D3];0;[.E2])+1/0", "1/0")]
    [InlineData("EVEN", "1/0+INDEX([.B1:.D3];[.E1];[.E2])", "1/0")]
    [InlineData("ODD", "INDEX([.B1:.D1];[.E1])", "E1")]
    public async Task IntegerParityKeepsLiveIndexPositions(string function, string operand, string expected)
    {
        using var input = Input(Cell($"of:={function}({operand})", "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Cells(zip).Single();
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("5", (string?)cell.Element(S + "v"));
        Assert.Contains(function + "(", formula.Value, StringComparison.Ordinal);
        Assert.Contains(expected, formula.Value, StringComparison.Ordinal);
        Assert.Contains("ROW()", formula.Value, StringComparison.Ordinal);
        Assert.Contains("COLUMN()", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("CLEAN(INDEX([.B1:.D3];[.E1]+1;0))", "E1")]
    [InlineData("UNICHAR(1/0+INDEX([.B1:.D1];[.E1]))", "1/0")]
    public async Task ScalarTextFormulasKeepLiveIndexPositions(string source, string operand)
    {
        using var input = Input(Cell("of:=" + source, "string", "x"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Cells(zip).Single();
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("str", (string?)cell.Attribute("t"));
        Assert.Equal("x", (string?)cell.Element(S + "v"));
        Assert.Contains(operand, formula.Value, StringComparison.Ordinal);
        Assert.Contains("ROW()", formula.Value, StringComparison.Ordinal);
        Assert.Contains("COLUMN()", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("INDEX([.B1:.D3];[.E1];[.E2])", "E2,E1")]
    [InlineData("(INDEX([.B1:.D3];[.E1];0))+1/0", "1/0")]
    [InlineData("ABS(1/0+INDEX([.B1:.D3];[.E1];[.E2]))", "ABS(")]
    public async Task WorksheetIndexExpressionsResolveLiveCoordinates(string source, string operand)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains(operand, formula.Value, StringComparison.Ordinal);
        Assert.Contains("INDEX(B1:D3,", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ROW()", formula.Value, StringComparison.Ordinal);
        Assert.Contains("COLUMN()", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("SUM(7;((INDEX([.B1:.D3];[.E1];0)));2)")]
    [InlineData("SUM(INDEX([.B1:.D3]);INDEX([.B1];[.E1];1))")]
    public async Task SumUsesWholeIndexSelection(string source)
    {
        using var input = Input(Cell("of:=" + source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("ISTEXT(INDEX(B1:D3,", formula.Value, StringComparison.Ordinal);
        Assert.Contains("SUM(", formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("ROW()", formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("COLUMN()", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("SUM", "float", "5")]
    [InlineData("ISODD", "boolean", "true")]
    public async Task ComputedIndexPositionsShareDecodingBeforeTruncation(string consumer, string cacheType, string cache)
    {
        var source = $"of:={consumer}(INDEX([.B1:.D3];[.E1]+1;[.E1]*2))";
        using var input = Input(Cell(source, cacheType, cache), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal(2, formula.Value.Split("DATEVALUE(", StringSplitOptions.None).Length - 1);
        Assert.Equal(2, formula.Value.Split("TRUNC(", StringSplitOptions.None).Length - 1);
        Assert.Contains("STANDARDIZE(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("*(2)", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Fact]
    public async Task IsRefChecksTheLiveIndexGeometryWithoutReadingTheSelectedValue()
    {
        const string source = "of:=ISREF((INDEX([.B1:.D3];[.E1]+1;[.E2])))";
        using var input = Input(Cell(source, "boolean", "true"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Cells(zip).Single();
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("b", (string?)cell.Attribute("t"));
        Assert.Equal("1", (string?)cell.Element(S + "v"));
        Assert.Contains("ROWS(B1:D3)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("COLUMNS(B1:D3)", formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("INDEX(B1:D3,", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Fact]
    public async Task IsFormulaPreservesTheIndexReferenceAndTestsAnArithmeticOperandAsAValue()
    {
        const string selection = "ISFORMULA((INDEX([.B1:.D3];[.E1]+1;[.E2])))";
        const string value = "ISFORMULA(INDEX([.B1:.D3];[.E1];[.E2])+0)";
        using var input = Input([Cell("of:=" + selection, "boolean", "true"), Cell("of:=" + value, "boolean", "false")], "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = Cells(zip);
        var formula = Assert.IsType<XElement>(cells[0].Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("_xlfn.ISFORMULA(INDEX(B1:D3,", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ROW()-ROW(INDEX(B1:D3,1,1))", formula.Value, StringComparison.Ordinal);
        Assert.Equal("ISREF(INDEX(B1:D3,E1,E2)+0)", (string?)cells[1].Element(S + "f"));
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=SUMPRODUCT(SLN(100;10;INDEX([.B1:.D3];[.E1];0)))", "B1:D3", null)]
    [InlineData("of:=SUMPRODUCT(IFERROR(SYD(INDEX([.B1:.D3];[.E1];0);10;5;INDEX([.B1:.C2];0;[.E2]));0))",
        "B1:D3", "B1:C2")]
    [InlineData("of:=SUMPRODUCT(SLN(100;10;INDEX([.B1:.D3];[.E1];0));[.G1:.G3])", "B1:D3", null)]
    public async Task DepreciationSlicesKeepLiveRangeEndpointsWithinSumProduct(string source, string first, string? second)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        var expression = formula.Value;
        Assert.Contains($"_xlfn.ISFORMULA((INDEX({first},", expression, StringComparison.Ordinal);
        Assert.Contains($"):INDEX({first},", expression, StringComparison.Ordinal);
        Assert.Contains("SUMPRODUCT(", expression, StringComparison.Ordinal);
        Assert.DoesNotContain("COLUMN()", expression, StringComparison.Ordinal);
        if (second is not null)
        {
            Assert.Contains($"):INDEX({second},", expression, StringComparison.Ordinal);
            Assert.Contains("_xlfn.EXPAND(", expression, StringComparison.Ordinal);
        }
        await Validate(output);
    }

    [Fact]
    public async Task ScalarIndexReferenceErrorCanBeOverriddenByASliceOperand()
    {
        using var input = Input(Cell("of:=SUMPRODUCT(SLN(INDEX([.B1:.D3];1;1);10;INDEX([.B1:.D3];0;2)))", "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Contains("NOT(ISREF(INDEX(B1:D3,1,1)))", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoSumOfYearsSchedulesFitOneLiveSumProduct()
    {
        const string source = "of:=SUMPRODUCT(SYD(100;10;INDEX([.B1:.D3];[.E1];[.E2]);2);SYD(45;0;INDEX([.G1:.H3];0;1);2))";
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("CHOOSE({1;2},E2,E1)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("INDEX(G1:H3,1,1):INDEX(G1:H3,", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("1/0+SLN(100;10;INDEX([.B1:.D3];[.E1];[.E2]))")]
    [InlineData("SLN(100;10;INDEX([.B1:.D3];[.E1];[.E2]))+1/0")]
    public async Task DepreciationProductsBindScalarDivisionBeforeComparingShapes(string argument)
    {
        using var input = Input(Cell($"of:=SUMPRODUCT({argument};[.G1:.G2])", "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Contains(",1/0,", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G1:G2", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("of:=RSQ(IFERROR(SLN(100;10;INDEX([.B1:.D3];[.E1];0));0);[.G1:.I1])", "RSQ(")]
    [InlineData("of:=STEYX(SYD(100;10;INDEX([.B1:.D3];[.E1];0);2);[.G1:.I1])", "AVERAGE(")]
    [InlineData("of:=SUMXMY2(SLN(100;10;INDEX([.B1:.D3];[.E1];0));[.G1:.I1])", "SUMSQ(")]
    [InlineData("of:=FORECAST(1/0;SYD(100;10;INDEX([.B1:.D3];[.E1];0);2);[.G1:.I1])", "FORECAST(")]
    public async Task PairedStatisticsRetainDepreciationSlicesAndTheirPeerRange(string source, string calculation)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("):INDEX(B1:D3,", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G1:I1", formula.Value, StringComparison.Ordinal);
        Assert.Contains(calculation, formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("COLUMN()", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=SUMPRODUCT(SLN(([.B1:.D3]);10;5))", "SUMPRODUCT(")]
    [InlineData("of:=CORREL(SYD([.B1:.D3];INDEX([.E1:.G3];0;1);5;2);[.H1:.J3])", "CORREL(")]
    public async Task DepreciationAcceptsCompleteWorksheetAreasInReductions(string source, string reduction)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("_xlfn.ISFORMULA(B1:D3)", formula.Value, StringComparison.Ordinal);
        Assert.Contains(reduction, formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=SUMPRODUCT(SLN(([.B1:.D3]+[.E1:.G2])*[.J1:.L1];10;5))", "_xlfn.TAKE(")]
    [InlineData("of:=SUMPRODUCT(SYD([.E1:.E3]/([.B1:.B3]*2+1);0;1;2))", "*NOT(ISTEXT(")]
    public async Task DepreciationPreservesLiveArithmeticInsideReductions(string source, string guard)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("_xlfn.ISFORMULA(B1:", formula.Value, StringComparison.Ordinal);
        Assert.Contains(guard, formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Fact]
    public async Task DepreciationReductionsShareRepeatedIndexSelections()
    {
        const string index = "INDEX([.B1:.D3];[.E1];[.E2])";
        using var input = Input(Cell($"of:=SUMPRODUCT(SLN(({index}*2)-({index}*2);0;1))", "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("B1:D3", formula.Value, StringComparison.Ordinal);
        Assert.Equal(2, formula.Value.Split("CHOOSE({1;2},", StringSplitOptions.None).Length);
        await Validate(output);
    }

    [Fact]
    public async Task IndexedSydArithmeticFitsOneScopeWithLivePeriods()
    {
        const string source = "of:=SUMPRODUCT(SYD((INDEX([.B1:.D3];[.M1];[.M2])+[.F1:.G2])*INDEX([.H1:.J3];[.M3];[.M4]);0;[.N1];[.N2]))";
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal(2, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        Assert.Contains("_xlfn.TAKE(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("N1", formula.Value, StringComparison.Ordinal);
        Assert.Contains("N2", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=SLN([.B1:.B5];10;5)", "B1:B5")]
    [InlineData("of:=SYD(100;10;[.B:.B]+[.C:.C];2)", "B:B")]
    public async Task ScalarDepreciationIntersectsAreasBeforeCoercingValues(string source, string range)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Cells(zip).Single();
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains($"_xlfn.ISFORMULA(INDEX({range},", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ROW()", formula.Value, StringComparison.Ordinal);
        Assert.Equal("5", cell.Element(S + "v")?.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=SUMPRODUCT(SLN([.B1:.B5];10;5))+SLN([.B1:.B5];10;5)", "SUMPRODUCT(")]
    [InlineData("of:=SLN([.B1:.B5];10;5)+SUMX2PY2(SLN([.B1:.B5];10;5);[.C1:.C5])", "SUM(")]
    public async Task ScalarAndReducedDepreciationShareOneScope(string source, string reducer)
    {
        using var input = Input(Cell(source, "float", "5"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal(2, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        Assert.Contains(reducer, formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=VDB(100;[.A2];5;1.5;4;2;(FALSE()))", "of:=VDB(100;[.A2];5;1.5;4;2;0)")]
    [InlineData("of:=VDB(TRUE();0;5;0;4;2;TRUE())", "of:=VDB(1;0;5;0;4;2;1)")]
    public async Task VariableBalanceLogicalLiteralsUseNumericOperands(string logical, string numeric)
    {
        using var input = Input([Cell(logical, "float", "1"), Cell(numeric, "float", "1")], "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = Cells(zip);
        var logicalFormula = Assert.IsType<XElement>(cells[0].Element(S + "f"));
        var numericFormula = Assert.IsType<XElement>(cells[1].Element(S + "f"));
        Assert.Equal(numericFormula.Value, logicalFormula.Value);
        await Validate(output);
    }

    [Theory]
    [InlineData("[.B2]")]
    [InlineData("INDEX([.B2:.C2];1;1)")]
    public async Task VariableBalanceKeepsOneLiveOperandWithoutPackingIt(string operand)
    {
        using var input = Input(Cell($"of:=VDB(100;{operand};5;1.5;4;2;FALSE())", "float", "37.2"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("B2", formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("CHOOSE({1},", formula.Value, StringComparison.Ordinal);
        await Validate(output);
    }

    [Fact]
    public async Task FormulaCachesRetainTypesPrecisionEmptyStringsAndMissingValues()
    {
        var cells = new[]
        {
            Cell("of:==SUM(2;3)", "float", "5.0000000000000000000001"),
            Cell("of:=TRUE()", "boolean", "true"),
            Cell("of:=CONCATENATE(\"_x0041_\";\" 世界\")", "string", "_x0041_ 世界"),
            Cell("of:=IF(TRUE();\"\";\"x\")", "string", ""),
            new XElement("table-cell", new XAttribute("formula", "of:=1+2"))
        };
        using var input = Input(cells, "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var actual = Cells(zip);
        Assert.Equal("1", actual[0].Element(S + "f")?.Attribute("ca")?.Value);
        Assert.Equal(new[] { "n", "b", "str", "str", null }, actual.Select(c => c.Attribute("t")?.Value));
        Assert.Equal(new[] { "5.0000000000000000000001", "1", "_x0041_ 世界", "", null }, actual.Select(c => c.Element(S + "v") is { } v ? System.Xml.XmlConvert.DecodeName(v.Value) : null));
        Assert.All(actual, c => Assert.Null(c.Element(S + "is")));
        Assert.Equal("CONCATENATE(\"_x0041_\",\" 世界\")", System.Xml.XmlConvert.DecodeName(actual[2].Element(S + "f")?.Value ?? ""));
        var calc = Read(zip, "xl/workbook.xml").Root?.Element(S + "calcPr");
        Assert.Equal("auto", calc?.Attribute("calcMode")?.Value);
        Assert.Equal("1", calc?.Attribute("fullCalcOnLoad")?.Value);
        Assert.Equal("1", calc?.Attribute("forceFullCalc")?.Value);
        await Validate(output);
    }

    [Fact]
    public async Task ExplicitCalcErrorCachesKeepErrorTypesWhileOrdinaryHashStringsRemainText()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Errors"><table:table-row>
            <table:table-cell xmlns:calcext="urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0" table:formula="of:=1/0" office:value-type="string" calcext:value-type="error"><text:p>#DIV/0!</text:p></table:table-cell>
            <table:table-cell table:formula="of:=CONCATENATE(&quot;#&quot;;&quot;DIV/0!&quot;)" office:value-type="string" office:string-value="#DIV/0!"/>
            </table:table-row></table:table>
            """);
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = Cells(zip);
        Assert.Equal(new[] { "e", "str" }, cells.Select(c => c.Attribute("t")?.Value));
        Assert.All(cells, c => Assert.Equal("#DIV/0!", c.Element(S + "v")?.Value));
        await Validate(output);
    }

    [Fact]
    public async Task AbsoluteNamedExpressionsAndRangesKeepScopeAndPrintTitles()
    {
        const string definitions = """
            <table:named-expressions>
            <table:named-range table:name="Amounts" table:cell-range-address="$'Data O''Brien'.$A$1:.$B$2"/>
            <table:named-expression table:name="Tax_Rate" table:expression="of:=0.2"/>
            <table:named-expression table:name="Net" table:expression="of:=SUM(Amounts)*(1-Tax_Rate)"/>
            </table:named-expressions>
            """;
        var local = """
            <table:named-expressions><table:named-expression table:name="Tax_Rate" table:expression="of:=0.3"/></table:named-expressions>
            <table:table-header-rows><table:table-row><table:table-cell table:formula="of:=Net+Tax_Rate" office:value-type="float" office:value="4"/></table:table-row></table:table-header-rows>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", definitions + "<table:table table:name=\"Data O'Brien\">" + local + "</table:table>");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        Assert.Equal(5, names.Length);
        Assert.Equal("'Data O''Brien'!$A$1:$B$2", names[0].Value);
        Assert.Equal("SUM(Amounts)*(1-Tax_Rate)", names[2].Value);
        Assert.Equal("0", names[3].Attribute("localSheetId")?.Value);
        Assert.Equal("_xlnm.Print_Titles", names[4].Attribute("name")?.Value);
        Assert.Null(names[0].Attribute("localSheetId"));
        await Validate(output);
    }

    [Theory]
    [InlineData("of:=SUM(")]
    [InlineData("of:=TODAY(1)")]
    [InlineData("of:=IFNA(NA())")]
    [InlineData("of:=IFNA(;1)")]
    [InlineData("of:=IFNA(NA();1;2)")]
    [InlineData("of:=PERMUTATIONA(3)")]
    [InlineData("of:=PERMUTATIONA(3;)")]
    [InlineData("of:=COMBIN(3)")]
    [InlineData("of:=COMBINA(;2)")]
    [InlineData("of:=PERMUT(3;2;1)")]
    [InlineData("of:=MULTINOMIAL()")]
    [InlineData("of:=MULTINOMIAL(;2)")]
    [InlineData("of:=DELTA()")]
    [InlineData("of:=GESTEP(;2)")]
    [InlineData("of:=DELTA(1;2;3)")]
    [InlineData("of:=ISEVEN()")]
    [InlineData("of:=ISODD(1;2)")]
    [InlineData("of:=EVEN()")]
    [InlineData("of:=ODD(1;2)")]
    [InlineData("of:=MROUND(1)")]
    [InlineData("of:=MROUND(1;)")]
    [InlineData("of:=MROUND(1;2;3)")]
    [InlineData("of:=POWER(1)")]
    [InlineData("of:=QUOTIENT(;2)")]
    [InlineData("of:=QUOTIENT(1;2;3)")]
    [InlineData("of:=CEILING(;2)")]
    [InlineData("of:=FLOOR(1;2;3;4)")]
    [InlineData("of:=COM.MICROSOFT.CEILING(1;)")]
    [InlineData("of:=COM.MICROSOFT.FLOOR.PRECISE(1;2;3)")]
    [InlineData("of:=CLEAN()")]
    [InlineData("of:=CLEAN(1;2)")]
    [InlineData("of:=NUMBERVALUE()")]
    [InlineData("of:=NUMBERVALUE(1;2;3;4)")]
    [InlineData("of:=UNICHAR()")]
    [InlineData("of:=UNICHAR(1;2)")]
    [InlineData("of:=ERROR.TYPE()")]
    [InlineData("of:=ERROR.TYPE(NA();1)")]
    [InlineData("of:=N()")]
    [InlineData("of:=T(1;2)")]
    [InlineData("of:=UNICODE()")]
    [InlineData("of:=ISFORMULA()")]
    [InlineData("of:=ISREF([.A1];[.A2])")]
    [InlineData("""of:=CELL("COL";[.A1];[.A2])""")]
    [InlineData("""of:=UNICODE("a";"b")""")]
    [InlineData("of:=COM.MICROSOFT.IFS()")]
    [InlineData("of:=COM.MICROSOFT.IFS(TRUE();1;FALSE())")]
    [InlineData("of:=COM.MICROSOFT.SWITCH(1;1)")]
    [InlineData("""of:=COM.MICROSOFT.TEXTJOIN("-";TRUE())""")]
    [InlineData("""of:=COM.MICROSOFT.TEXTJOIN("-";;"item")""")]
    [InlineData("""of:=COM.MICROSOFT.TEXTJOIN("-";TRUE();)""")]
    [InlineData("of:=NOW(;)")]
    [InlineData("of:=1+")]
    [InlineData("of:=1 2")]
    [InlineData("of:=()")]
    [InlineData("of:=SUM(1+;2)")]
    [InlineData("of:=\"unfinished")]
    [InlineData("of:=[.A0]")]
    [InlineData("of:=[.A1:.2]")]
    [InlineData("of:=1e+")]
    [InlineData("of:=1;")]
    [InlineData("of:=BITRSHIFT(7;)")]
    [InlineData("of:=COTH()")]
    [InlineData("of:=COT()")]
    [InlineData("of:=ASINH(1;2)")]
    [InlineData("of:=ACOT()")]
    [InlineData("of:=RADIANS(1;2)")]
    [InlineData("of:=FACT()")]
    [InlineData("of:=FACTDOUBLE(1;2)")]
    [InlineData("of:=SQRT()")]
    [InlineData("of:=LOG(1;2;3)")]
    [InlineData("of:=MOD(1)")]
    [InlineData("of:=MOD(1;2;3)")]
    public async Task MalformedExpressionsFailInBothPolicies(string formula)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Input(Cell(formula, "float", "5"), "");
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, new MemoryStream(), new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    public static IEnumerable<object[]> LargeFormulaBoundaries() =>
    [
        ["of:=MULTINOMIAL({1E308;1})", "numeric literal bound"],
        ["of:=AVERAGEA({-1E308;1})", "numeric literal bound"],
        ["of:=COM.MICROSOFT.NETWORKDAYS.INTL(61;62;1;{\"1E308\"})", "numeric literal bound"],
        ["of:=" + string.Concat(Enumerable.Repeat("ABS(", 64)) + "1E308" + new string(')', 64), "64-function nesting bound"],
        ["of:=" + string.Concat(Enumerable.Repeat("ABS(", 64)) + "4503599627370495.5" + new string(')', 64), "64-function nesting bound"],
        ["of:=AVERAGEA({" + string.Join(';', Enumerable.Repeat("1.2345678912345678", 420)) + "})", "formula-length bound"]
    ];

    [Theory]
    [MemberData(nameof(LargeFormulaBoundaries))]
    public async Task LargeFormulaConstantsRespectNativeLimits(string formula, string message)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Input(Cell(formula, "float", "5"), "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
            Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
            Assert.Contains(message, error.Diagnostic.Message);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.net;[.A1];_xlpm.net*2)", "Unsupported formula function: COM.MICROSOFT.LET.")]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.net;N([.A1:.B2]);_xlpm.net)", "Unsupported formula function: COM.MICROSOFT.LET.")]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.net;N([.B2]);_xlpm.net;1;_xlpm.net)", "Unsupported formula function: COM.MICROSOFT.LET.")]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.net;_xlpm.fee*2;_xlpm.fee;N([.B2]);_xlpm.net)", "Unsupported formula function: COM.MICROSOFT.LET.")]
    [InlineData("of:=COM.MICROSOFT.LET(_xlpm.net;N([.B2]);COM.MICROSOFT.LET(_xlpm.net;N([.C2]);_xlpm.net))", "Unsupported formula function: COM.MICROSOFT.LET.")]
    [InlineData("of:=MYSTERY(1)", "Unsupported formula function: MYSTERY.")]
    [InlineData("of:=IFNA([.A1:.A2];1)", "IFNA arguments require scalar values")]
    [InlineData("of:=ERROR.TYPE([.A1:.A2])", "ERROR.TYPE arguments require scalar values")]
    [InlineData("of:=ERROR.TYPE([.A1]~[.B1])", "reference unions")]
    [InlineData("of:=N([.A1:.A2]+1)", "N arguments require scalar values")]
    [InlineData("of:=SUMPRODUCT(BITAND([.A2:.A3]+1;3))", "Explicit areas")]
    [InlineData("of:=BITRSHIFT([.A1]~[.B1];2)", "Explicit reference operators")]
    [InlineData("of:=SUMPRODUCT(COSH([.A2:.A3]+1))", "trigonometric functions require scalar arguments. Explicit areas")]
    [InlineData("of:=COTH([.A1]~[.B1])", "trigonometric functions require scalar arguments. Explicit reference operators")]
    [InlineData("of:=SUMPRODUCT(ACOT([.A2:.A3]+1))", "trigonometric functions require scalar arguments. Explicit areas")]
    [InlineData("of:=SUMPRODUCT(SEC([.A2:.A3]+1))", "trigonometric functions require scalar arguments. Explicit areas")]
    [InlineData("of:=DEGREES([.A1]~[.B1])", "trigonometric functions require scalar arguments. Explicit reference operators")]
    [InlineData("of:=SUMPRODUCT(FACT([.A2:.A3]+1))", "FACT requires a scalar argument. Explicit areas")]
    [InlineData("of:=FACTDOUBLE([.A1]~[.B1])", "FACTDOUBLE requires a scalar argument. Explicit reference operators")]
    [InlineData("of:=PERMUTATIONA([.A1:.A2];3)", "PERMUTATIONA requires scalar arguments. Explicit areas")]
    [InlineData("of:=PERMUTATIONA(3;[.A1]~[.B1])", "PERMUTATIONA requires scalar arguments. Explicit reference operators")]
    [InlineData("of:=COMBIN([.A1:.A2];3)", "COMBIN requires scalar arguments. Explicit areas")]
    [InlineData("of:=PERMUT(3;[.A1]~[.B1])", "PERMUT requires scalar arguments. Explicit reference operators")]
    [InlineData("of:=MULTINOMIAL([.A1]~[.B1])", "MULTINOMIAL requires separate number sequences.")]
    [InlineData("of:=GESTEP([.A1];[.B1:.B2])", "GESTEP requires scalar arguments. Explicit areas")]
    [InlineData("of:=DELTA([.A1]~[.B1])", "DELTA requires scalar arguments. Explicit reference operators")]
    [InlineData("of:=ISEVEN([.A1:.A2])", "ISEVEN requires a scalar argument. Explicit areas")]
    [InlineData("of:=ISODD([.A1]~[.B1])", "ISODD requires a scalar argument. Explicit reference operators")]
    [InlineData("of:=ISODD(INDEX([.A1:.A2];0;1;1))", "INDEX in a parity operand requires at most three arguments")]
    [InlineData("of:=ODD([.A1:.A2])", "ODD requires a scalar argument. Explicit areas")]
    [InlineData("of:=MROUND([.A1];[.B1:.B2])", "MROUND requires scalar arguments. Explicit areas")]
    [InlineData("of:=QUOTIENT([.A1:.A2];[.B1])", "QUOTIENT requires scalar arguments. Explicit areas")]
    [InlineData("of:=CEILING([.A1];[.B1:.B2])", "CEILING requires scalar arguments. Explicit areas")]
    [InlineData("of:=FLOOR(7;3;[.A1]~[.B1])", "FLOOR requires scalar arguments. Explicit reference operators")]
    [InlineData("of:=EVEN([.A1]~[.B1])", "EVEN requires a scalar argument. Explicit reference operators")]
    [InlineData("of:=XIRR({-100;230;-132};{45292;45657;46022};XIRR({-100;125};{45292;45657}))", "Nested XIRR calls")]
    [InlineData("of:=MIRR(IF(TRUE();[.B1:.B3];[.C1:.C3]);0;0)", "conditional payment areas")]
    [InlineData("of:=PV([.B1:.B3];4;100)", "Explicit areas")]
    [InlineData("of:=PMT([.B1]~[.C1];4;100)", "Explicit reference operators")]
    [InlineData("of:=NPER(0.05;[.B1:.B3];100)", "Explicit areas")]
    [InlineData("of:=RATE(2;230;-100;-362;0;[.B1:.B3])", "Explicit areas")]
    [InlineData("of:=PPMT(0.05;2;4;1000;0;[.B1:.B3])", "Explicit areas")]
    [InlineData("of:=CUMPRINC(0.05;4;1000;1;3;[.B1:.B3])", "Explicit areas")]
    [InlineData("of:=SUMPRODUCT(VDB(100;10;5;1;INDEX([.B1:.B3];0;1)))", "requires a scalar worksheet formula")]
    [InlineData("""of:=SUMPRODUCT(SLN(100;10;INDEX([.B1:.B3];0;1)&""))""", "as a complete operand or input to supported arithmetic")]
    [InlineData("of:=SLN([.B1:.B3]+ABS([.E1]);10;5)", "Scalar depreciation requires worksheet areas")]
    [InlineData("of:=FV(INDEX([.B1:.B3];0;1;1);4;-50;-500)", "requires at most three arguments")]
    [InlineData("of:=SLN(100;10;INDEX([.B1:.B3]+1;2;1))", "requires one explicit worksheet range.")]
    [InlineData("of:=SLN(100;10;INDEX([$First.$B$1:$Last.$B$3];2;1))", "requires one explicit worksheet range.")]
    [InlineData("of:=FV(INDEX([.B1]~[.B2];1;1);4;-50;-500)", "INDEX in a finance operand requires one explicit worksheet range.")]
    [InlineData("of:=FVSCHEDULE(100;Rates)", "cannot distinguish a named scalar")]
    [InlineData("of:=FVSCHEDULE(100;[.B1:.B3]/100)", "computed schedule with an unreduced area")]
    [InlineData("of:=FV(RATE(2;230;-100;-362);2;230;-100)", "RATE in a function that combines LET scopes")]
    [InlineData("of:=CLEAN([.A1:.A2])", "CLEAN requires a scalar argument. Explicit areas")]
    [InlineData("of:=CLEAN([.A1]~[.B1])", "CLEAN requires a scalar argument. Explicit reference operators")]
    [InlineData("of:=NUMBERVALUE([.A1:.A2])", "NUMBERVALUE requires a scalar argument. Explicit areas")]
    [InlineData("of:=CLEAN(INDEX([.A1:.A2];0;1;1))", "INDEX in a CLEAN operand requires at most three arguments")]
    [InlineData("of:=UNICHAR([.A1:.A2])", "UNICHAR requires a scalar argument. Explicit areas")]
    [InlineData("of:=UNICHAR(INDEX([.A1:.A2]+1;0;1))", "INDEX in a UNICHAR operand requires one explicit worksheet range.")]
    [InlineData("of:=T([.A1]~[.B1])", "Explicit reference operators")]
    [InlineData("of:=ORG.OPENOFFICE.ERRORTYPE([.A1])", "Unsupported formula function: ORG.OPENOFFICE.ERRORTYPE.")]
    [InlineData("of:=UNICODE([.A1:.A2])", "UNICODE arguments require scalar values")]
    [InlineData("of:=UNICODE([.A1]~[.B1])", "Explicit reference operators")]
    [InlineData("of:=ISFORMULA([.A1:.A2])", "Explicit area arguments")]
    [InlineData("of:=ISFORMULA([.A1]~[.B1])", "single-cell reference")]
    [InlineData("of:=COM.MICROSOFT.IFS([.A1:.A2]>0;1)", "Explicit areas")]
    [InlineData("of:=COM.MICROSOFT.SWITCH([.A1]~[.B1];1;3)", "Explicit reference operators")]
    [InlineData("of:=SUMPRODUCT(COM.MICROSOFT.SWITCH([.A2:.A3];1;3))", "Explicit areas")]
    [InlineData("of:=COM.MICROSOFT.IFS(TRUE();;FALSE();2)", "omitted argument")]
    [InlineData("of:=COM.MICROSOFT.SWITCH(1;1;;2)", "omitted argument")]
    [InlineData("""of:=COM.MICROSOFT.TEXTJOIN("-";[.C1:.C2];[.A1:.B3])""", "arguments require scalar values")]
    [InlineData("""of:=COM.MICROSOFT.TEXTJOIN("-";TRUE();[.A1]~[.B1])""", "Explicit reference operators")]
    [InlineData("""of:=COM.MICROSOFT.TEXTJOIN("-";TRUE();[$First.$A$1:$Last.$B$2])""", "area spanning multiple worksheets")]
    [InlineData("of:=COM.MICROSOFT.CONCAT([.A1]~[.A2])", "Explicit reference operators")]
    [InlineData("of:=COM.MICROSOFT.CONCAT([$First.$A$1:$Last.$B$2])", "area spanning multiple worksheets")]
    [InlineData("of:=COM.MICROSOFT.FOO()", "Unsupported formula function: COM.MICROSOFT.FOO.")]
    [InlineData("""of:=CELL("WIDTH";[.B2])""", "width measurements differ")]
    [InlineData("""of:=CELL("ADDRESS";[$Main.B2:$Other.B2])""", "reference on one worksheet")]
    [InlineData("""of:=CELL("CONTENTS")""", "omitted reference is circular")]
    [InlineData("""of:=CELL("ROW";IF([.B1];2;[.D4]))""", "must return a contiguous worksheet reference")]
    [InlineData("of:=TEXT([.B1];[.C1])", "TEXT requires a literal format")]
    [InlineData("""of:=TEXT([.B1];IF([.C1];"000";"hh:mm:ss.???"))""", "format is outside the supported")]
    [InlineData("""of:=TEXT([.B1];"[<75]0;0")""", "format is outside the supported")]
    [InlineData("""of:=TEXT([.B1];"# ????/????")""", "format is outside the supported")]
    [InlineData("other:=SUM(1)", "formula namespace")]
    [InlineData("of:=['file:///unread.ods'#$Sheet.A1]", "External formula references")]
    [InlineData("of:={1;2|3;4}", "array or label")]
    [InlineData("of:='Label'", "Quoted labels")]
    [MemberData(nameof(TextJoinBeyondNativeArity))]
    [MemberData(nameof(SwitchBeyondNativeArity))]
    public async Task UnsupportedFormulaKeepsItsCacheOnlyWithAnExplicitLossWarning(string formula, string message)
    {
        using var input = Input(Cell(formula, "float", "5"), "", ReferenceSheets);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Cells(zip).Single();
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("5", cell.Element(S + "v")?.Value);
        input.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, new MemoryStream(), new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("A1", error.Diagnostic.Cell);
    }

    public static IEnumerable<object[]> TextJoinBeyondNativeArity() =>
        [[TextJoinWithArguments(253), "XLSX limit of 252 text arguments"]];

    public static IEnumerable<object[]> TextJoinAtNativeArity() =>
        [[TextJoinWithArguments(252), "_xlfn.TEXTJOIN(\"\",TRUE()," + string.Join(',', Enumerable.Repeat("\"x\"", 252)) + ")"]];

    private static string TextJoinWithArguments(int count) =>
        "of:=COM.MICROSOFT.TEXTJOIN(\"\";TRUE();" + string.Join(';', Enumerable.Repeat("\"x\"", count)) + ")";

    public static IEnumerable<object[]> BranchesAtNativeArity() =>
    [
        ["of:=COM.MICROSOFT.IFS(" + string.Join(';', Enumerable.Repeat("FALSE();0", 126)) + ";TRUE();9)",
            "_xlfn.IFS(" + string.Join(',', Enumerable.Repeat("FALSE(),0", 126)) + ",TRUE(),9)"],
        ["of:=COM.MICROSOFT.SWITCH(1;" + string.Join(';', Enumerable.Repeat("0;9", 126)) + ";7)",
            "_xlfn.SWITCH(1," + string.Join(',', Enumerable.Repeat("0,9", 126)) + ",7)"]
    ];

    public static IEnumerable<object[]> SwitchBeyondNativeArity() =>
        [["of:=COM.MICROSOFT.SWITCH(1;" + string.Join(';', Enumerable.Repeat("0;9", 127)) + ")", "126 value/result pairs"]];

    [Fact]
    public async Task RepeatedFormulaContentEqualsExplicitlyExpandedCellsWithoutDroppingCaches()
    {
        var cell = Cell("of:=[.A1]+[.$A$1]", "float", "8");
        cell.Add(new XAttribute("number-columns-repeated", "2"));
        using var input = Input(cell, "table:number-rows-repeated=\"2\"");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = Cells(zip);
        Assert.Equal(new[] { "A1", "B1", "A2", "B2" }, cells.Select(c => c.Attribute("r")?.Value));
        Assert.All(cells, c => { Assert.Equal("A1+$A$1", c.Element(S + "f")?.Value); Assert.Equal("8", c.Element(S + "v")?.Value); });
        using var expanded = Input(new[] { Cell("of:=[.A1]+[.$A$1]", "float", "8"), Cell("of:=[.A1]+[.$A$1]", "float", "8") }, "table:number-rows-repeated=\"2\"");
        using var control = await Convert(expanded);
        Assert.Equal(control.ToArray(), output.ToArray());
    }

    internal static XElement Cell(string formula, string type, string value)
    {
        var attribute = type switch { "string" => "string-value", "boolean" => "boolean-value", "date" => "date-value", "time" => "time-value", _ => "value" };
        return new("table-cell", new XAttribute("formula", formula), new XAttribute("value-type", type), new XAttribute(attribute, value));
    }
    internal static MemoryStream Input(XElement cell, string rowAttributes) => Input(new[] { cell }, rowAttributes);
    internal static MemoryStream Input(XElement cell, string rowAttributes, params string[] worksheetNames)
        => Input([cell], rowAttributes, worksheetNames);
    internal static MemoryStream Input(IEnumerable<XElement> cells, string rowAttributes)
        => Input(cells, rowAttributes, []);
    private static MemoryStream Input(IEnumerable<XElement> cells, string rowAttributes, string[] worksheetNames)
    {
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var row = new XElement(table + "table-row");
        foreach (var cell in cells)
        {
            row.Add(new XElement(table + "table-cell", cell.Attributes().Select(a => new XAttribute((a.Name.LocalName is "formula" or "number-columns-repeated" ? table : office) + a.Name.LocalName, a.Value))));
        }
        var xml = row.ToString(SaveOptions.DisableFormatting);
        if (rowAttributes.Length != 0) { xml = xml.Insert(xml.IndexOf(' '), " " + rowAttributes); }
        var followingSheets = string.Concat(worksheetNames.Select(name =>
            new XElement(table + "table", new XAttribute(table + "name", name)).ToString(SaveOptions.DisableFormatting)));
        return SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Formulas\">" + xml + "</table:table>" + followingSheets);
    }
    internal static async Task<MemoryStream> Convert(MemoryStream input)
    {
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        return output;
    }
    internal static XElement[] Cells(ZipArchive zip) => Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
    internal static XDocument Read(ZipArchive zip, string name) => SpreadsheetConversionTests.ReadXml(zip, name);

    internal static void AssertMutationFailsOnlyIntent(string path, string expectations, string address, string field, string replacement, string affectedIntent)
        => AssertMutationFailsOnlyIntent(path, expectations, address, field, _ => replacement, affectedIntent);

    internal static void AssertMutationFailsOnlyIntent(string path, string expectations, string address, string field,
        Func<string, string> mutate, string affectedIntent)
    {
        const string part = "xl/worksheets/sheet1.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = Read(zip, part);
            var cell = xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address);
            var element = cell.Element(S + field) ?? throw new InvalidDataException();
            element.Value = mutate(element.Value);
            zip.GetEntry(part)?.Delete();
            using var stream = zip.CreateEntry(part).Open();
            xml.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expectations, affectedIntent));
        Assert.Empty(ContentExpectations.Check(path, expectations, affectedIntent == "content" ? "calculations" : "content"));
    }
    internal static async Task Validate(MemoryStream output)
    {
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-formula-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try { await File.WriteAllBytesAsync(path, output.ToArray()); Assert.Empty(TargetValidation.Validate(path)); }
        finally { File.Delete(path); }
    }
}
