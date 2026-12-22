using Xunit;
using ZapretManager.Desktop;

public class KinqMemoryTests
{
    [Theory]
    [InlineData("complete","connectivity","all","success",18,18,true)]
    [InlineData("cancelled","connectivity","all","success",18,18,false)]
    [InlineData("complete","connectivity","youtube","success",3,3,false)]
    [InlineData("complete","tcp","all","success",18,18,false)]
    [InlineData("complete","connectivity","all","partial",17,18,false)]
    [InlineData("complete","connectivity","all","success",1,1,false)]
    [InlineData("complete","connectivity","all","success",17,18,false)]
    public void OnlyFullSuiteCanRememberAutomatically(string status,string mode,string group,string result,int passed,int total,bool expected)
        => Assert.Equal(expected,DesktopSession.KinqMemoryIsFullSuccess(status,mode,group,result,passed,total));
}
